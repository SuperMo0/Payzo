using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Signed JSON (RFC 7515), put together by hand. So these tests don't check our library with itself, and can also write
/// what it would never write.
/// </summary>
internal static class Jws
{
    public static string Sign(object header, object payload, ECDsa key)
    {
        var start = Start(header, payload);
        return $"{start}.{Base64Url.EncodeToString(key.SignData(Encoding.ASCII.GetBytes(start), HashAlgorithmName.SHA256))}";
    }

    public static string Unsigned(object header, object payload) => $"{Start(header, payload)}.";

    public static string SignWithText(object header, object payload, byte[] secret)
    {
        var start = Start(header, payload);
        return $"{start}.{Base64Url.EncodeToString(HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes(start)))}";
    }

    /// <summary>Checks the signature with a key from a key set, and gives both parts.</summary>
    public static (JsonElement Header, JsonElement Payload) Open(string jwt, JsonElement keySet)
    {
        var parts = jwt.Split('.');
        var header = JsonElement.Parse(Base64Url.DecodeFromChars(parts[0]));
        var published = keySet.GetProperty("keys").EnumerateArray().Single(key => key.GetProperty("kid").GetString() == header.GetProperty("kid").GetString());
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new() { X = BytesOf(published, "x"), Y = BytesOf(published, "y") },
        });
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256));
        return (header, JsonElement.Parse(Base64Url.DecodeFromChars(parts[1])));
    }

    private static byte[] BytesOf(JsonElement key, string name) => Base64Url.DecodeFromChars(key.GetProperty(name).GetString());

    private static string Start(object header, object payload) =>
        $"{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(header))}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload))}";
}
