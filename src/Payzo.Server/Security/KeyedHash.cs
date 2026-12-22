using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Security;

/// <summary>
/// Turns text into something that finds it again and gives it away to nobody. A hash without a key wouldn't do for
/// a phone number or a code: there are so few that a thief could try them all. Each purpose has a key of its own, made
/// from the one in the settings with HKDF (RFC 5869), so a hash from one place never counts in another.
/// </summary>
internal sealed class KeyedHash(IOptions<Keys> keys)
{
    public const int KeySize = 32;

    private readonly byte[] _secret = Convert.FromBase64String(keys.Value.Hashing);

    /// <param name="purpose">What the hash is for: a fixed label, such as <c>phone-lookup</c>.</param>
    /// <param name="text">The text, always written the same way.</param>
    /// <returns>64 hexadecimal digits.</returns>
    public string Of(string purpose, string text)
    {
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, _secret, KeySize, info: Encoding.UTF8.GetBytes(purpose));
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)));
    }
}
