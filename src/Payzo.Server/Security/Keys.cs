using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
using Payzo.Server.Operations;

namespace Payzo.Server.Security;

/// <summary>
/// The server's secrets. They come from its settings and never touch the database, so a stolen copy of the
/// database is of no use without them. docs/adr/0002-keys-and-encryption.md says how to make and change them.
/// </summary>
internal sealed class Keys
{
    /// <summary>
    /// Certificates that open the keys of Data Protection, each in PEM with its private RSA key. The first one
    /// locks new keys. The others stay for good, because older keys need them.
    /// </summary>
    public string[] DataProtection { get; init; } = [];

    /// <summary>
    /// Makes the keyed hashes (<see cref="KeyedHash"/>): 32 random bytes in base64.
    /// </summary>
    public string Hashing { get; init; } = "";

    /// <summary>
    /// Shows banks that it is Payzo that connects: a certificate in PEM with its private RSA key, signed by itself. Only
    /// <c>IBankingKeys</c> may use it, and docs/adr/0004-bank-connection.md says why.
    /// </summary>
    public string BankConnection { get; init; } = "";

    /// <summary>
    /// Sign Payzo's messages to banks: certificates in PEM, each with its private elliptic key (P-256). The first one
    /// signs. Banks learn the public half of every one, so a new key stands here as the second for a day before it moves up,
    /// and the old one stays for a week behind it. Only <c>IBankingKeys</c> may use them.
    /// </summary>
    public string[] BankMessages { get; init; } = [];

    /// <summary>
    /// Locks the messages between Payzo and banks that are kept as proof: a certificate in PEM, <b>without</b> its private RSA key.
    /// That one opens them all, and is never on a server (docs/adr/0010-kept-messages.md).
    /// </summary>
    public string BankArchive { get; init; } = "";

    /// <summary>
    /// Show Google, Apple and the others who carry notifications that they come from Payzo (RFC 8292): certificates in PEM, each with
    /// its private elliptic key (P-256). A phone takes notifications only with the key that it was given when it switched them on.
    /// New ones get the first, so a new key moves in at the front, and the old one stays behind it until the phones have changed.
    /// </summary>
    public string[] Push { get; init; } = [];

    /// <summary>What NIST asks for at least (SP 800-57, table 2).</summary>
    private const int ShortestKey = 2048;

    /// <summary>What is kept for years needs more: the length above counts only until the end of 2030 (SP 800-57, table 4).</summary>
    private const int ShortestArchiveKey = 3072;

    /// <summary>What ES256 signs with.</summary>
    private const int EllipticKey = 256;

    /// <summary>Reads a certificate with its private key. Answers null if it isn't one, or if the key is too short.</summary>
    public static X509Certificate2? ReadCertificate(string pem)
    {
        try
        {
            var certificate = X509Certificate2.CreateFromPem(pem, pem);
            return certificate.GetRSAPrivateKey() is { KeySize: >= ShortestKey } || certificate.GetECDsaPrivateKey() is { KeySize: EllipticKey } ? certificate : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Reads a certificate that only locks. Answers null if it isn't one, or if the key is too short.</summary>
    public static X509Certificate2? ReadArchiveCertificate(string pem)
    {
        try
        {
            var certificate = X509Certificate2.CreateFromPem(pem);
            return certificate.GetRSAPublicKey() is { KeySize: >= ShortestArchiveKey } ? certificate : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Checks the secrets before the server starts. What it says never contains one.</summary>
    internal sealed class Validator(IHostEnvironment environment, IConfiguration configuration) : IValidateOptions<Keys>
    {
        private const string Public = "is one of the public ones for a developer's own computer";

        public ValidateOptionsResult Validate(string? name, Keys options)
        {
            (string Setting, string? Wrong)[] found =
            [
                .. options.DataProtection.DefaultIfEmpty("").Select((pem, i) => ($"{nameof(DataProtection)}:{i}", WhatIsWrongWithCertificate(pem))),
                (nameof(Hashing), WhatIsWrongWithKey(options.Hashing)),
                .. configuration.IsWorker() ? [] : WhatIsWrongWithBankKeys(options), // it never talks to a bank, and shouldn't get them
                .. options.Push.DefaultIfEmpty("").Select((pem, i) => ($"{nameof(Push)}:{i}", WhatIsWrongWithCertificate(pem, isElliptic: true))),
            ];
            string[] failures = [.. from one in found where one.Wrong is not null select $"Keys:{one.Setting} {one.Wrong}"];
            return failures is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }

        private IEnumerable<(string Setting, string? Wrong)> WhatIsWrongWithBankKeys(Keys options) =>
        [
            (nameof(BankConnection), WhatIsWrongWithCertificate(options.BankConnection)),
            .. options.BankMessages.DefaultIfEmpty("").Select((pem, i) => ($"{nameof(BankMessages)}:{i}", WhatIsWrongWithCertificate(pem, isElliptic: true))),
            (nameof(BankArchive), WhatIsWrongWithArchive(options)),
        ];

        private string? WhatIsWrongWithCertificate(string pem, bool isElliptic = false)
        {
            if (pem.Length == 0)
            {
                return "is missing";
            }

            using var certificate = ReadCertificate(pem);
            return certificate is null || (certificate.GetECDsaPrivateKey() is not null) != isElliptic
                    ? $"is not a certificate in PEM with its private {(isElliptic ? "elliptic key (P-256)" : $"RSA key of {ShortestKey} bits or more")}"
                : IsPublic(certificate.Subject.Contains("local-only", StringComparison.Ordinal)) ? Public
                : null;
        }

        private string? WhatIsWrongWithArchive(Keys options)
        {
            var pem = options.BankArchive;
            if (pem.Length == 0)
            {
                return "is missing";
            }

            if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            {
                return "has its private key in it, which opens every message that was ever kept. It must not be on any server: take it away from here, and make a new pair";
            }

            using var certificate = ReadArchiveCertificate(pem);
            return certificate is null ? $"is not a certificate in PEM with an RSA key of {ShortestArchiveKey} bits or more"
                : IsPublic(certificate.Subject.Contains("local-only", StringComparison.Ordinal)) ? Public
                : WhoseKeyIs(certificate, options) is { } other ? $"has the same key as {nameof(Keys)}:{other}, so this server could read what it keeps"
                : null;
        }

        private static string? WhoseKeyIs(X509Certificate2 archive, Keys options)
        {
            (string Setting, string Pem)[] others = [.. options.DataProtection.Select((pem, i) => ($"{nameof(DataProtection)}:{i}", pem)), (nameof(BankConnection), options.BankConnection)];
            return others.FirstOrDefault(other => ReadCertificate(other.Pem)?.GetPublicKey().AsSpan().SequenceEqual(archive.GetPublicKey()) is true).Setting;
        }

        private string? WhatIsWrongWithKey(string key)
        {
            var bytes = new byte[KeyedHash.KeySize];
            return key.Length == 0 ? "is missing"
                : !Convert.TryFromBase64String(key, bytes, out var length) || length != bytes.Length ? $"is not {bytes.Length} bytes in base64"
                : !bytes.AsSpan().ContainsAnyExcept((byte)0) ? "is nothing but zeros"
                : IsPublic(bytes.AsSpan().StartsWith("local-only"u8)) ? Public
                : null;
        }

        private bool IsPublic(bool isForDevelopment) => isForDevelopment && !environment.IsDevelopment();
    }
}
