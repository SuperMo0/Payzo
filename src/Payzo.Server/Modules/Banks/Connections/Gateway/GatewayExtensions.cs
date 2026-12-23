using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Client;
using OpenIddict.Client.SystemNetHttp;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Operations;
using Payzo.Server.Security;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

internal static class GatewayExtensions
{
    /// <summary>
    /// A connection for each gateway in the settings. The settings are read here already, because each gets HTTP clients of
    /// its own. If something is wrong with them, <see cref="BanksSettings.Validator"/> stops the server.
    /// </summary>
    public static void AddGateways(this IHostApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddOpenIddict().AddClient(client =>
        {
            // The last one is for asking how a payment stands, which no person has to allow.
            client.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().AllowClientCredentialsFlow();
            client.SetStateTokenLifetime(LinkBelongsToThisPerson.LinkLasts);
            // The state is encrypted and signed by Data Protection, with the keys that all copies of the server share.
            // OpenIddict wants keys of its own all the same, and never uses them. LinkBelongsToThisPerson makes sure
            // that a state counts once, so there is no need for its table.
            client.UseDataProtection();
            client.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
            client.DisableTokenStorage();

            client.UseAspNetCore()
                .DisableAutomaticAuthenticationSchemeForwarding()
                // The program in front of the server speaks HTTPS. The settings make sure that every address has it.
                .DisableTransportSecurityRequirement()
                .Configure(options => options.CookieBuilder = HostCookies.Named("payzo-bank-link"));

            client.UseSystemNetHttp()
                // By itself, OpenIddict tries again up to four times and waits longer each time. A code works only once, and
                // the person is waiting, so they decide whether to try again.
                .Configure(options => options.HttpResiliencePipeline = null);
            client.AddEventHandler(LinkBelongsToThisPerson.Descriptor);
        });
        services.AddOptions<OpenIddictClientSystemNetHttpOptions>().Configure<IBankingKeys>((options, keys) =>
            options.HttpClientHandlerActions.Add((registration, handler) =>
            {
                handler.ServerCertificateCustomValidationCallback = (_, shown, _, errors) => IsTheGateway(registration, shown, errors);
                // OpenIddict shows the certificate only where OAuth wants it. A gateway's door may let nobody in without.
                if (handler.ClientCertificates.Count == 0)
                {
                    handler.ClientCertificates.Add(keys.Connection);
                }
            }));
        services.AddOptions<OpenIddictClientOptions>().Configure<IOptions<BanksSettings>, IBankingKeys>((options, settings, keys) =>
        {
            options.RedirectionEndpointUris.AddRange(settings.Value.ReturnAddresses);
            options.Registrations.AddRange(settings.Value.Gateways.Select(gateway => Register(gateway, keys)));
        });

        foreach (var gateway in builder.Configuration.GetSection($"{BanksSettings.Section}:{nameof(BanksSettings.Gateways)}").Get<GatewaySettings[]>() ?? [])
        {
            services.AddScoped<IBankConnection>(provider => ActivatorUtilities.CreateInstance<GatewayConnection>(provider, gateway));
            services.AddHttpClient(GatewayConnection.HttpClientFor(gateway.Id), client => client.MaxResponseContentBufferSize = LargestAnswer)
                .ConfigurePrimaryHttpMessageHandler(provider => new SocketsHttpHandler
                {
                    AllowAutoRedirect = false, // a token goes only to the address in the settings
                    SslOptions =
                    {
                        ClientCertificates = [provider.GetRequiredService<IBankingKeys>().Connection],
                        CertificateChainPolicy = PolicyFor(gateway.Certificate),
                    },
                })
                .AddStandardResilienceHandler(options =>
                {
                    // A person is waiting (BanksSettings.Patience). By itself, this takes up to 30 seconds.
                    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                    options.Retry.MaxRetryAttempts = 1;
                    options.Retry.Delay = TimeSpan.FromMilliseconds(200);
                    options.Retry.RepeatOnlyWhatIsSafe();
                    options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(7);
                })
                .SelectPipelineBy(_ => GatewayConnection.BankOf);
        }
    }

    /// <summary>
    /// In bytes. The usual answer about a payment has 7,000, and one with ten lines of money that came back has 35,000. A bank that answers with
    /// more than this is broken, or wants us to run out of room: every answer about a payment is kept (docs/adr/0010-kept-messages.md).
    /// </summary>
    private const int LargestAnswer = 256 * 1024;

    private static OpenIddictClientRegistration Register(GatewaySettings gateway, IBankingKeys keys) => new()
    {
        RegistrationId = gateway.Id,
        ProviderName = gateway.Id,
        Issuer = gateway.Issuer,
        ConfigurationEndpoint = new Uri(gateway.ServerAddress!, ".well-known/openid-configuration"),
        ClientId = gateway.ClientId,
        ClientType = ClientTypes.Confidential,
        Scopes = { Scopes.OfflineAccess, GatewayConnection.AccountPermission, GatewayConnection.PaymentsPermission },
        // Not for signing: this is where OpenIddict looks for the certificate to show.
        SigningCredentials = { new SigningCredentials(new X509SecurityKey(keys.Connection), SecurityAlgorithms.RsaSha256) },
        ClientAuthenticationMethods = { ClientAuthenticationMethods.SelfSignedTlsClientAuth },
        CodeChallengeMethods = { CodeChallengeMethods.Sha256 },
        Properties = { [nameof(GatewaySettings.Certificate)] = PolicyFor(gateway.Certificate) },
    };

    /// <summary>Null means the usual check, which every browser makes.</summary>
    private static X509ChainPolicy? PolicyFor(string certificate) => certificate.Length == 0 ? null : new()
    {
        TrustMode = X509ChainTrustMode.CustomRootTrust,
        CustomTrustStore = { X509Certificate2.CreateFromPem(certificate) },
        RevocationMode = X509RevocationMode.NoCheck, // the settings name it, and changing them takes it back
    };

    /// <summary>
    /// The same check as <see cref="SslClientAuthenticationOptions.CertificateChainPolicy"/> makes, for the kind of handler
    /// that OpenIddict needs, which doesn't have it.
    /// </summary>
    private static bool IsTheGateway(OpenIddictClientRegistration registration, X509Certificate2? shown, SslPolicyErrors errors)
    {
        if (registration.Properties.GetValueOrDefault(nameof(GatewaySettings.Certificate)) is not X509ChainPolicy policy)
        {
            return errors == SslPolicyErrors.None;
        }

        using var chain = new X509Chain { ChainPolicy = policy.Clone() };
        return errors is SslPolicyErrors.None or SslPolicyErrors.RemoteCertificateChainErrors && shown is not null && chain.Build(shown);
    }
}
