using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Security;

/// <summary>
/// The server's secret keys. They come from its settings and never touch the database, so a stolen copy
/// of the database is of no use without them. Each has one purpose, so one that leaks opens nothing else.
/// A key is 32 random bytes in base64: <c>openssl rand -base64 32</c>.
/// </summary>
internal sealed class Keys
{
    /// <summary>Encrypts names, phone numbers and other personal data.</summary>
    public KeyVersions PersonalData { get; init; } = new();

    /// <summary>Encrypts the hashes of PINs.</summary>
    public KeyVersions Pins { get; init; } = new();

    /// <summary>Signs access tokens.</summary>
    public KeyVersions AccessTokens { get; init; } = new();

    /// <summary>
    /// Makes the keyed hash that finds a phone number. It has no versions: with a new key, the hashes of
    /// all customers have to be made again (docs/adr/0002-keys-and-encryption.md).
    /// </summary>
    public string PhoneLookup { get; init; } = "";

    /// <summary>Makes the keyed hash of the codes we send.</summary>
    public string Codes { get; init; } = "";

    /// <summary>Checks the keys before the server starts. What it says never contains a key.</summary>
    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<Keys>
    {
        public ValidateOptionsResult Validate(string? name, Keys options)
        {
            (string Setting, string Key)[] keys =
            [
                .. options.PersonalData.Named(nameof(PersonalData)),
                .. options.Pins.Named(nameof(Pins)),
                .. options.AccessTokens.Named(nameof(AccessTokens)),
                (nameof(PhoneLookup), options.PhoneLookup),
                (nameof(Codes), options.Codes),
            ];
            string[] failures =
            [
                .. from key in keys
                let wrong = WhatIsWrongWith(key.Key)
                where wrong is not null
                select $"Keys:{key.Setting} {wrong}",
                .. from key in keys
                where key.Key.Length > 0
                group key.Setting by key.Key into same
                where same.Count() > 1
                select $"Keys:{string.Join(" and Keys:", same)} are the same key: each purpose and version needs its own",
            ];
            return failures is [] ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }

        private string? WhatIsWrongWith(string key)
        {
            var bytes = new byte[KeyVersions.Size];
            if (key.Length == 0)
            {
                return "is missing";
            }

            if (!Convert.TryFromBase64String(key, bytes, out var length) || length != KeyVersions.Size)
            {
                return $"is not {KeyVersions.Size} bytes in base64";
            }

            return !environment.IsDevelopment() && bytes.AsSpan().StartsWith("local-only"u8)
                ? "is one of the public keys for a developer's own computer"
                : null;
        }
    }
}

/// <summary>
/// The versions of one key, by number. New data uses <see cref="Current"/> and says which version that
/// was, so older data stays readable. To change a key: add a new version to every copy of the server,
/// and only then make it the current one.
/// </summary>
internal sealed class KeyVersions
{
    /// <summary>How many bytes every key has.</summary>
    public const int Size = 32;

    public byte Current { get; init; }

    public Dictionary<byte, string> Versions { get; init; } = [];

    public byte[] CurrentKey => Convert.FromBase64String(Versions[Current]);

    public bool TryGet(byte version, [NotNullWhen(true)] out byte[]? key)
    {
        key = Versions.TryGetValue(version, out var text) ? Convert.FromBase64String(text) : null;
        return key is not null;
    }

    /// <summary>Each version with the name of its setting. Without a current one, that is what is missing.</summary>
    public IEnumerable<(string Setting, string Key)> Named(string setting)
    {
        if (!Versions.ContainsKey(Current))
        {
            yield return (Current == 0 ? $"{setting}:Current" : $"{setting}:Versions:{Current}", "");
        }

        foreach (var (version, key) in Versions)
        {
            yield return ($"{setting}:Versions:{version}", key);
        }
    }
}
