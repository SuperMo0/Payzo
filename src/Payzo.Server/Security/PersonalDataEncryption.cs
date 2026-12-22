using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Payzo.Server.Security;

/// <summary>
/// Text that only the server can read. A column for personal data has this type, so nobody can store plain text
/// there by accident.
/// </summary>
internal readonly record struct EncryptedText(string Value)
{
    /// <summary>For the table's configuration: <c>builder.Property(…).HasConversion(EncryptedText.Column)</c>.</summary>
    public static ValueConverter<EncryptedText, string> Column { get; } = new(text => text.Value, value => new(value));
}

/// <summary>
/// Encrypts names, phone numbers, bank account numbers and other personal data with ASP.NET Core Data Protection.
/// Each text is bound to its place, such as <c>accounts.customers.phone/{id}</c>: moved to another row or column, it
/// can't be read any more.
/// </summary>
internal sealed class PersonalDataEncryption(IDataProtectionProvider provider)
{
    public EncryptedText Encrypt(string text, string place) => new(ProtectorOf(place).Protect(text));

    /// <exception cref="System.Security.Cryptography.CryptographicException">The text was changed, or belongs to another place.</exception>
    public string Decrypt(EncryptedText text, string place) => ProtectorOf(place).Unprotect(text.Value);

    private IDataProtector ProtectorOf(string place) => provider.CreateProtector("Payzo.PersonalData", place);
}
