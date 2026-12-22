using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Options;

namespace Payzo.Server.Security;

/// <summary>
/// Text that only the server can read. A column for personal data has this type, so nobody can store
/// plain text there by accident.
/// </summary>
/// <param name="Bytes">The key's version (1 byte), the nonce (12), the tag (16) and the encrypted text.</param>
internal readonly record struct EncryptedText(byte[] Bytes)
{
    /// <summary>For the table's configuration: <c>builder.Property(…).HasConversion(EncryptedText.Column)</c>.</summary>
    public static ValueConverter<EncryptedText, byte[]> Column { get; } = new(text => text.Bytes, bytes => new(bytes));
}

/// <summary>
/// Encrypts text with AES-256-GCM, which also notices any change. Each text is bound to its place, such
/// as <c>accounts.customers.phone/{id}</c>: moved to another row or column, it can't be read any more.
/// </summary>
internal class Encryption(KeyVersions keys)
{
    private const int NonceStart = 1;
    private static readonly int TagStart = NonceStart + AesGcm.NonceByteSizes.MaxSize;
    private static readonly int TextStart = TagStart + AesGcm.TagByteSizes.MaxSize;

    public EncryptedText Encrypt(string text, string place)
    {
        var plain = Encoding.UTF8.GetBytes(text);
        var result = new byte[TextStart + plain.Length];
        result[0] = keys.Current;
        var nonce = result.AsSpan(NonceStart..TagStart);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(keys.CurrentKey, AesGcm.TagByteSizes.MaxSize);
        aes.Encrypt(nonce, plain, result.AsSpan(TextStart..), result.AsSpan(TagStart..TextStart), Encoding.UTF8.GetBytes(place));
        return new(result);
    }

    /// <exception cref="CryptographicException">The text was changed, or belongs to another place.</exception>
    public string Decrypt(EncryptedText text, string place)
    {
        var bytes = text.Bytes;
        if (bytes.Length < TextStart || !keys.TryGet(bytes[0], out var key))
        {
            throw new CryptographicException("Not encrypted with a key that this server has.");
        }

        var plain = new byte[bytes.Length - TextStart];
        using var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize);
        aes.Decrypt(
            bytes.AsSpan(NonceStart..TagStart), bytes.AsSpan(TextStart..), bytes.AsSpan(TagStart..TextStart), plain,
            Encoding.UTF8.GetBytes(place));
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>Encrypts names, phone numbers, bank account numbers and other personal data.</summary>
internal sealed class PersonalDataEncryption(IOptions<Keys> keys) : Encryption(keys.Value.PersonalData);
