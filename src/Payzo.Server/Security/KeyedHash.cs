using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Security;

/// <summary>
/// Turns text into something that finds it again and gives it away to nobody. A hash without a key wouldn't do for
/// a phone number or a code: there are so few that a thief could try them all.
/// </summary>
internal sealed class KeyedHash(IOptions<Keys> keys)
{
    public const int KeySize = 32;

    private readonly byte[] _key = Convert.FromBase64String(keys.Value.PhoneLookup);

    /// <param name="purpose">What the hash is for, such as <c>accounts.phone</c>. The same text gets another hash for each.</param>
    /// <param name="text">The text, always written the same way.</param>
    /// <returns>64 hexadecimal digits.</returns>
    public string Of(string purpose, string text) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{purpose}/{text}")));
}
