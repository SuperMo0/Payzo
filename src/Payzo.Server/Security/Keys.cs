using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;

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
    /// Makes the keyed hashes (<see cref="KeyedHash"/>) that find phone numbers, and those of codes: 32 random bytes in
    /// base64.
    /// </summary>
    public string PhoneLookup { get; init; } = "";

    /// <summary>Reads a certificate with its private key. Answers null if it isn't one.</summary>
    public static X509Certificate2? ReadCertificate(string pem)
    {
        try
        {
            var certificate = X509Certificate2.CreateFromPem(pem, pem);
            return certificate.GetRSAPrivateKey() is null ? null : certificate;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Checks the secrets before the server starts. What it says never contains one.</summary>
    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<Keys>
    {
        private const string Public = "is one of the public ones for a developer's own computer";

        public ValidateOptionsResult Validate(string? name, Keys options)
        {
            (string Setting, string? Wrong)[] found =
            [
                .. options.DataProtection.DefaultIfEmpty("").Select((pem, i) => ($"{nameof(DataProtection)}:{i}", WhatIsWrongWithCertificate(pem))),
                (nameof(PhoneLookup), WhatIsWrongWithKey(options.PhoneLookup)),
            ];
            string[] failures = [.. from one in found where one.Wrong is not null select $"Keys:{one.Setting} {one.Wrong}"];
            return failures is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }

        private string? WhatIsWrongWithCertificate(string pem)
        {
            if (pem.Length == 0)
            {
                return "is missing";
            }

            using var certificate = ReadCertificate(pem);
            return certificate is null ? "is not a certificate with its private RSA key, in PEM"
                : IsPublic(certificate.Subject.Contains("local-only", StringComparison.Ordinal)) ? Public
                : null;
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
