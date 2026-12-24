using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace BankMessages;

/// <summary>Turns a key that signs messages into what both sides need of it.</summary>
public static class MessageKeys
{
    /// <summary>Names a key by its fingerprint (RFC 7638), so both sides call it the same.</summary>
    /// <param name="key">On the curve P-256. It can stand for one that never leaves its hardware.</param>
    public static ECDsaSecurityKey Of(ECDsa key)
    {
        var named = new ECDsaSecurityKey(key);
        named.KeyId = Base64UrlEncoder.Encode(named.ComputeJwkThumbprint());
        return named;
    }

    /// <summary>What everybody may see: the public halves, as a key set (RFC 7517).</summary>
    public static PublicKeySet Publish(IEnumerable<ECDsaSecurityKey> keys) => new([.. keys.Select(PublicHalfOf)]);

    /// <summary>One of them, also if the key has only this half.</summary>
    public static PublicKey PublicHalfOf(ECDsaSecurityKey key)
    {
        var point = key.ECDsa.ExportParameters(includePrivateParameters: false).Q;
        return new(key.KeyId, Base64UrlEncoder.Encode(point.X), Base64UrlEncoder.Encode(point.Y));
    }
}

public sealed record PublicKeySet([property: JsonPropertyName("keys")] IReadOnlyList<PublicKey> Keys);

/// <summary>An elliptic key (RFC 7518, section 6.2.1) that checks signatures.</summary>
public sealed record PublicKey(
    [property: JsonPropertyName("kid")] string Id,
    [property: JsonPropertyName("x")] string X,
    [property: JsonPropertyName("y")] string Y)
{
    [JsonPropertyName("kty")]
    public string Type { get; } = JsonWebAlgorithmsKeyTypes.EllipticCurve;

    [JsonPropertyName("crv")]
    public string Curve { get; } = JsonWebKeyECTypes.P256;

    [JsonPropertyName("use")]
    public string Use { get; } = JsonWebKeyUseNames.Sig;

    [JsonPropertyName("alg")]
    public string Algorithm { get; } = SecurityAlgorithms.EcdsaSha256;
}
