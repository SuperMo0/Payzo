using System.Security.Cryptography.X509Certificates;
using BankGateway.CoreSystem;
using BankGateway.Database;
using BankGateway.Linking;
using BankGateway.Messages;
using BankGateway.News;
using BankGateway.Protection;
using BankGateway.Settings;
using BankMessages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation;
using Quartz;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway;

/// <summary>
/// Puts the gateway into a bank's program: <c>AddBankGateway</c>, an <see cref="ICoreSystem"/> for each bank, a way to
/// sign in, and <c>UseBankGateway</c>. README.md beside this project has the whole program.
/// </summary>
public static class GatewayExtensions
{
    /// <summary>What the tokens are for. Only this gateway takes them.</summary>
    internal const string Audience = "bank";

    /// <summary>
    /// The name of the HTTP client that brings partners what the gateway tells them by itself. A program can put handlers around it, as the test bank
    /// does. It must never replace the one inside, which follows no redirects: these messages have account numbers in them.
    /// </summary>
    public const string MessagesClient = "messages-to-partners";

    /// <param name="signInScheme">
    /// The bank's own page, where a customer signs in and chooses an account: any ASP.NET Core authentication scheme that
    /// answers with the reference of the new link (<see cref="SignInRequest.LinkClaim"/>). The gateway challenges it with
    /// what it knows (<see cref="SignInRequest"/>).
    /// </param>
    public static void AddBankGateway(this IHostApplicationBuilder builder, string signInScheme)
    {
        var services = builder.Services;
        services.AddOptions<GatewaySettings>().BindConfiguration(GatewaySettings.Section).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewaySettings>, GatewaySettings.Validator>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<GatewayKeys>();
        services.AddSingleton(new SignInScheme(signInScheme));
        services.AddScoped<LinkRequests>();

        services.AddDbContext<GatewayDbContext>((provider, options) => options
            .UseNpgsql(Settings(provider).Database, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", GatewayDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        builder.AddProtectionKeys();

        // Below this, OpenIddict logs what partners ask for, and that has phone numbers in it.
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        // The gateway looks for something to tell every second, and otherwise each look would be in the log.
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);

        AddLinking(services, isDevelopment: builder.Environment.IsDevelopment());
        AddMessages(services);
        services.AddLocalization();
        services.AddRazorPages();
        services.AddHealthChecks();
        AddCertificates(services);
    }

    /// <summary>OpenID Connect with the rules of the FAPI 2.0 Security Profile. OpenIddict does all of it.</summary>
    private static void AddLinking(IServiceCollection services, bool isDevelopment)
    {
        services.AddOpenIddict()
            .AddCore(core =>
            {
                core.UseEntityFrameworkCore().UseDbContext<GatewayDbContext>().ReplaceDefaultEntities<Guid>();
                // What has ended is deleted every hour or so, once it is a day old. A request that a partner pushed is among it.
                core.UseQuartz().SetMinimumTokenLifespan(TimeSpan.FromDays(1)).SetMinimumAuthorizationLifespan(TimeSpan.FromDays(1));
            })
            .AddServer(server =>
            {
                server.SetPushedAuthorizationEndpointUris("par")
                    .SetTokenEndpointUris("token")
                    .SetUserInfoEndpointUris("userinfo")
                    .SetRevocationEndpointUris("revoke")
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .AllowClientCredentialsFlow()
                    .RegisterScopes(Scopes.OpenId, Scopes.OfflineAccess, LinkPermissions.Account, LinkPermissions.Payments, LinkPermissions.Fees, PartnerPermissions.PaymentStatus, PartnerPermissions.AccountName)
                    // What a partner asks for never passes through a browser.
                    .RequirePushedAuthorizationRequests()
                    .RequireProofKeyForCodeExchange()
                    // A partner is known by its certificate, and its tokens are worth nothing without it.
                    .EnableSelfSignedTlsClientAuthentication()
                    .UseClientCertificateBoundAccessTokens()
                    // Here OpenIddict's own choices don't fit. FAPI 2.0 wants a code to end after a minute, and a pushed
                    // request before ten. Nearly all of that is for the person, who may have to look for a password. A new
                    // refresh token at every use could get lost on the way, and FAPI advises against it. Whoever agreed
                    // shouldn't have to do it again every two weeks, and has to after a year, however often the link is used.
                    .SetAuthorizationCodeLifetime(TimeSpan.FromSeconds(60))
                    .Configure(options => options.RequestTokenLifetime = TimeSpan.FromMinutes(9))
                    .DisableRollingRefreshTokens()
                    .DisableSlidingRefreshTokenExpiration()
                    .SetRefreshTokenLifetime(TimeSpan.FromDays(365))
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(5));

                var pages = server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough()
                    .EnableStatusCodePagesIntegration();
                if (isDevelopment)
                {
                    pages.DisableTransportSecurityRequirement();
                }

                // No passwords, and no signed assertions either: a token has to be bound to a certificate.
                server.Configure(options =>
                {
                    options.ClientAuthenticationMethods.Clear();
                    options.ClientAuthenticationMethods.Add(ClientAuthenticationMethods.SelfSignedTlsClientAuth);
                    // OpenIddict would also take the partner's secret itself as its proof (PKCE, "plain").
                    options.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
                });
                server.AddEventHandler(CheckPushedRequest.Descriptor);
                server.AddEventHandler(EndLinkWithToken.Descriptor);
                server.AddEventHandler(OneTokenForALink.Descriptor);
                server.AddEventHandler(PartnersOwnToken.Descriptor);

                // Tokens are for nobody but the gateway, so Data Protection makes them. As JWTs they would need the key that
                // signs messages: every link would end when that key is changed, and a thief of it could make tokens. So a
                // JWT isn't even read here.
                server.UseDataProtection();
                server.AddEphemeralEncryptionKey(); // OpenIddict wants one all the same, and never uses it
                server.RemoveEventHandler(OpenIddictServerHandlers.Protection.ValidateIdentityModelToken.Descriptor);
            })
            .AddValidation(validation =>
            {
                validation.UseLocalServer();
                validation.UseAspNetCore();
                validation.AddAudiences(Audience);
                validation.UseDataProtection();
                validation.RemoveEventHandler(OpenIddictValidationHandlers.Protection.ValidateIdentityModelToken.Descriptor);
            });

        services.AddOptions<OpenIddictServerOptions>().Configure<IOptions<GatewaySettings>, GatewayKeys>((options, settings, keys) =>
        {
            var (people, servers) = (settings.Value.PublicAddress!, settings.Value.ServerAddress!);
            options.Issuer = people;
            // People come to one address, and servers to the other.
            options.AuthorizationEndpointUris.AddRange([new Uri(people, "authorize"), new Uri("authorize", UriKind.Relative)]);
            options.MtlsPushedAuthorizationEndpointAliasUri = new Uri(servers, "par");
            options.MtlsTokenEndpointAliasUri = new Uri(servers, "token");
            options.MtlsUserInfoEndpointAliasUri = new Uri(servers, "userinfo");
            options.MtlsRevocationEndpointAliasUri = new Uri(servers, "revoke");

            // They sign who somebody is (the ID token), and partners find them at /.well-known/jwks.
            options.SigningCredentials.AddRange(keys.Signing.Select(key => new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256)));
        });
    }

    /// <summary>ISO 20022 in signed envelopes, for everything after the link.</summary>
    private static void AddMessages(IServiceCollection services)
    {
        services.AddSingleton<SignedMessages>();
        services.AddSingleton<PublishedKeys>();
        services.AddScoped<GivenAnswers>();
        services.AddScoped<PartnerMessages>();
        services.AddScoped<PaymentOrders>();
        services.AddHttpClient(PartnerMessages.KeysClient, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(2); // a person is waiting for the partner's app
            client.MaxResponseContentBufferSize = 64 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false }); // only to the address in the settings
        services.AddHttpClient(MessagesClient, client =>
        {
            client.Timeout = NewsSender.Patience;
            client.MaxResponseContentBufferSize = 64 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<NewsSender>();
        services.AddSingleton<PaymentNews>();
        services.AddQuartz(quartz =>
        {
            Run<ForgetAnswers>(quartz, ForgetAnswers.Every);
            Run<TellPartners>(quartz, TellPartners.Every);
            Run<LookThroughDays>(quartz, LookThroughDays.Every);
        });
        services.AddQuartzHostedService();

        static void Run<TJob>(IQuartzBuilder quartz, TimeSpan every)
            where TJob : IJob =>
            quartz.ScheduleJob<TJob>(trigger => trigger.StartNow().WithSimpleSchedule(schedule => schedule.WithInterval(every).RepeatForever()));
    }

    /// <summary>Takes a partner's certificate from the connection, or from the program in front that checked it.</summary>
    private static void AddCertificates(IServiceCollection services)
    {
        services.AddCertificateForwarding(_ => { });
        services.AddOptions<CertificateForwardingOptions>().Configure<IOptions<GatewaySettings>>((options, settings) =>
        {
            options.CertificateHeader = settings.Value.ClientCertificateHeader;
            options.HeaderConverter = header => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(header));
        });
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            // The program in front can have any address. Nobody else reaches this one.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });
    }

    /// <summary>
    /// Brings the gateway's tables up to date, makes the next key that protects its tokens if it is time, and tells it which
    /// partners the settings name. Run it before every new version, and after changing a partner.
    /// </summary>
    public static async Task MigrateBankGatewayAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().Database.MigrateAsync();
        await ProtectionKeys.MakeKeyIfNeededAsync(services);
        await Partners.SaveAsync(scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>(), Settings(services).Partners);
    }

    /// <summary>
    /// Adds the gateway's pages and addresses. Call it first: it also brings signing in, and what a browser may do with
    /// the bank's pages.
    /// </summary>
    public static void UseBankGateway(this WebApplication app)
    {
        var settings = Settings(app.Services);
        // Without this, OpenIddict would find out only at the first request that something is wrong with its settings.
        _ = app.Services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue;
        ProtectionKeys.Check(app.Services);
        if (settings.ClientCertificateHeader.Length > 0)
        {
            app.UseForwardedHeaders();
            app.UseCertificateForwarding();
        }

        app.UseStatusCodePagesWithReExecute("/link-problem");
        app.UseExceptionHandler("/link-problem");
        app.Use(PageRules.ApplyAsync);
        app.UseRouting();
        app.UseAuthentication();
        // After signing in, because the language comes with the request that a partner pushed.
        app.UseRequestLocalization(options =>
        {
            options.SetDefaultCulture("ar");
            options.SupportedCultures = [System.Globalization.CultureInfo.InvariantCulture];
            options.SupportedUICultures = [new("ar"), new("en")];
            options.RequestCultureProviders = [new CustomRequestCultureProvider(LinkRequests.LanguageAsync), new CookieRequestCultureProvider()];
        });
        app.UseAuthorization();

        app.MapStaticAssets();
        app.MapRazorPages().WithStaticAssets();
        app.MapLinkedPerson();
        app.MapBalance();
        app.MapPayments();
        app.MapAccountName();
        app.MapHealthChecks("/health");
    }

    private static GatewaySettings Settings(IServiceProvider services) => services.GetRequiredService<IOptions<GatewaySettings>>().Value;
}

/// <summary>What a person can allow, each on its own.</summary>
public static class LinkPermissions
{
    /// <summary>See the person's name and account, and read its balance.</summary>
    public const string Account = "account";

    /// <summary>Send payments from the account.</summary>
    public const string Payments = "payments";

    /// <summary>Collect an agreed fee from a shop's account.</summary>
    public const string Fees = "fees";
}

/// <summary>What a partner can do with a token of its own, which stands for no person. Each token is for only one of these.</summary>
public static class PartnerPermissions
{
    /// <summary>Ask how the payments stand that it has sent. Nothing else, and nobody else's.</summary>
    public const string PaymentStatus = "payment-status";

    /// <summary>Ask whose account a number is. Nothing else about it.</summary>
    public const string AccountName = "account-name";
}

/// <param name="Name">The scheme with which the bank signs people in.</param>
internal sealed record SignInScheme(string Name);
