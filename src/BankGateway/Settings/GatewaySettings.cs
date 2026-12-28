using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BankGateway.Settings;

/// <summary>
/// Everything a bank decides about its gateway, in the section <c>Gateway</c> of its settings. Checked when the program
/// starts, and what is wrong is said in one go.
/// </summary>
public sealed class GatewaySettings
{
    public const string Section = "Gateway";

    /// <summary>The PostgreSQL database of the gateway. It shares it with nothing else, not even the core system.</summary>
    [Required]
    public string Database { get; init; } = "";

    /// <summary>Where people come with their browser. It is also the name of this gateway for its partners (the issuer).</summary>
    [Required]
    public Uri? PublicAddress { get; init; }

    /// <summary>Where the partners' servers come, each with its certificate.</summary>
    [Required]
    public Uri? ServerAddress { get; init; }

    /// <summary>
    /// The header in which the program in front of the gateway passes on a partner's certificate, in base64. That program
    /// checks the certificate and throws away a header from outside, and nobody may reach the gateway around it. Empty if
    /// nothing is in front.
    /// </summary>
    public string ClientCertificateHeader { get; init; } = "";

    /// <summary>One bank, or several that share this gateway.</summary>
    [MinLength(1)]
    public BankSettings[] Banks { get; init; } = [];

    /// <summary>The apps that may ask people for access to their accounts.</summary>
    public PartnerSettings[] Partners { get; init; } = [];

    public KeySettings Keys { get; init; } = new();

    /// <param name="id">What a partner asked for. It may be left out if there is only one bank.</param>
    internal BankSettings? FindBank(string? id) =>
        string.IsNullOrEmpty(id) && Banks is [var only] ? only : Banks.SingleOrDefault(bank => bank.Id == id);

    internal PartnerSettings FindPartner(string? id) => Partners.Single(partner => partner.Id == id);

    /// <summary>The ids of the partners that hear by themselves what happens to their payments.</summary>
    internal string[] PartnersToTell => [.. Partners.Where(partner => partner.MessagesAddress is not null).Select(partner => partner.Id)];

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<GatewaySettings>
    {
        private const string ClientAuthentication = "1.3.6.1.5.5.7.3.2";

        public ValidateOptionsResult Validate(string? name, GatewaySettings options)
        {
            string[] wrong =
            [
                .. Addresses(options).Where(address => address.Value is not null && !IsSafe(address.Value)).Select(address => $"{address.Name} has to begin with https"),
                .. options.Banks.GroupBy(bank => bank.Id).Where(same => same.Count() > 1 || same.Key.Length == 0).Select(same => $"Banks: each needs an Id of its own, and \"{same.Key}\" isn't"),
                .. options.Partners.GroupBy(partner => partner.Id).Where(same => same.Count() > 1 || same.Key.Length == 0).Select(same => $"Partners: each needs an Id of its own, and \"{same.Key}\" isn't"),
                .. options.Partners.Where(partner => partner.ReturnAddresses is []).Select(partner => $"Partners: {partner.Id} has no ReturnAddresses"),
                .. options.Partners.Where(partner => partner.KeysAddress is null).Select(partner => $"Partners: {partner.Id} has no KeysAddress"),
                .. from partner in options.Partners
                   from problem in partner.Certificates.DefaultIfEmpty("").Select(WhatIsWrongForPartner).OfType<string>()
                   select $"Partners: a certificate of {partner.Id} {problem}",
                .. WhatIsWrongWithKeys(nameof(KeySettings.Signing), options.Keys.Signing, KeySettings.EllipticKeyOf, "an elliptic private key (P-256)"),
                .. WhatIsWrongWithKeys(nameof(KeySettings.Encryption), options.Keys.Encryption, certificate => certificate.GetRSAPrivateKey(), "a private RSA key"),
            ];
            return wrong is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(wrong.Select(one => $"{Section}:{one}."));
        }

        private static IEnumerable<(string Name, Uri? Value)> Addresses(GatewaySettings options) =>
        [
            (nameof(PublicAddress), options.PublicAddress),
            (nameof(ServerAddress), options.ServerAddress),
            .. from partner in options.Partners
               from address in partner.ReturnAddresses
               select ($"Partners: a return address of {partner.Id}", (Uri?)address),
            .. options.Partners.Select(partner => ($"Partners: the KeysAddress of {partner.Id}", partner.KeysAddress)),
            .. options.Partners.Select(partner => ($"Partners: the MessagesAddress of {partner.Id}", partner.MessagesAddress)),
        ];

        private bool IsSafe(Uri address) => address.IsAbsoluteUri && (address.Scheme == Uri.UriSchemeHttps || environment.IsDevelopment());

        /// <summary>What the gateway needs to know a partner by: OpenIddict reads only this kind back from its table.</summary>
        private string? WhatIsWrongForPartner(string pem)
        {
            using var certificate = KeySettings.Read(pem);
            return certificate is null || WhatIsWrong(pem) is not null ? WhatIsWrong(pem)
                : certificate.GetRSAPublicKey() is null ? "has to have an RSA key"
                : !certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData) ? "has to be signed by itself"
                : !certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().SelectMany(use => use.EnhancedKeyUsages.Cast<Oid>()).Any(use => use.Value == ClientAuthentication)
                    ? "isn't for signing in as a client (extendedKeyUsage=clientAuth)"
                : null;
        }

        private IEnumerable<string> WhatIsWrongWithKeys(
            string setting, string[] pems, Func<X509Certificate2, AsymmetricAlgorithm?> privateKeyOf, string kind) =>
            from one in pems.DefaultIfEmpty("").Index()
            let problem = WhatIsWrong(one.Item, privateKeyOf, kind)
            where problem is not null
            select $"Keys:{setting}:{one.Index} {problem}";

        private string? WhatIsWrong(string pem, Func<X509Certificate2, AsymmetricAlgorithm?>? privateKeyOf = null, string kind = "")
        {
            if (pem.Length == 0)
            {
                return "is missing";
            }

            using var certificate = KeySettings.Read(pem);
            return certificate is null ? "is not a certificate in PEM"
                : privateKeyOf is not null && privateKeyOf(certificate) is null ? $"comes without {kind}"
                : certificate.Subject.Contains("local-only", StringComparison.Ordinal) && !environment.IsDevelopment()
                    ? "is one of the public ones for a developer's own computer"
                : null;
        }
    }
}

/// <summary>A bank whose customers can link their accounts here.</summary>
public sealed class BankSettings
{
    /// <summary>A short name for programs, such as <c>jasmine</c>. It never changes.</summary>
    public string Id { get; init; } = "";

    /// <summary>What people read.</summary>
    public NameSettings Name { get; init; } = new();

    /// <summary>Something to say at the top of every page of this bank. Usually empty.</summary>
    public NameSettings Notice { get; init; } = new();
}

/// <summary>An app that may ask people for access to their accounts.</summary>
public sealed class PartnerSettings
{
    /// <summary>What the partner calls itself when it asks (its <c>client_id</c>).</summary>
    public string Id { get; init; } = "";

    /// <summary>What people read before they agree.</summary>
    public NameSettings Name { get; init; } = new();

    /// <summary>The only addresses that people are sent back to.</summary>
    public Uri[] ReturnAddresses { get; init; } = [];

    /// <summary>
    /// The certificates that the partner's servers show, each in PEM, with an RSA key and signed by itself. The partner
    /// sends them, and never a private key. Two of them let the partner change from one to the next.
    /// </summary>
    public string[] Certificates { get; init; } = [];

    /// <summary>Where the partner publishes the keys that check its signatures (a key set, RFC 7517). The gateway asks there, and nowhere else.</summary>
    public Uri? KeysAddress { get; init; }

    /// <summary>
    /// Where the partner wants to hear by itself that something has happened to a payment. The gateway brings its messages there, and nowhere else.
    /// Null if the partner wants none. Then nothing is written down for it either.
    /// </summary>
    public Uri? MessagesAddress { get; init; }
}

/// <summary>A name or a sentence in both languages.</summary>
public sealed class NameSettings
{
    public string Ar { get; init; } = "";

    public string En { get; init; } = "";

    /// <summary>In the language of the page that is being made.</summary>
    public override string ToString() => CultureInfo.CurrentUICulture.Name == "en" ? En : Ar;
}

/// <summary>The gateway's own secrets: certificates in PEM, each with its private key.</summary>
public sealed class KeySettings
{
    /// <summary>
    /// Elliptic keys (P-256). The first one signs everything the gateway says to partners. They learn the public half of
    /// every one, so a new key stands here as the second for a day before it moves up, and the old one stays for a week
    /// behind it.
    /// </summary>
    public string[] Signing { get; init; } = [];

    /// <summary>
    /// RSA keys. The first one locks the keys in the gateway's database, which protect the tokens that partners keep. The
    /// others stay behind it, because older keys need them. Without its key a link ends.
    /// </summary>
    public string[] Encryption { get; init; } = [];

    /// <summary>The private key that signs with ES256, or null if the certificate has another kind.</summary>
    internal static ECDsa? EllipticKeyOf(X509Certificate2 certificate) => certificate.GetECDsaPrivateKey() is { KeySize: 256 } key ? key : null;

    /// <summary>Answers null if it isn't a certificate, or if the private key belongs to another one.</summary>
    internal static X509Certificate2? Read(string pem)
    {
        try
        {
            return pem.Contains("PRIVATE KEY-----", StringComparison.Ordinal)
                ? X509Certificate2.CreateFromPem(pem, pem)
                : X509Certificate2.CreateFromPem(pem);
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            return null;
        }
    }
}
