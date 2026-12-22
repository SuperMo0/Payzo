using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <summary>
/// The public half of the key that a phone uses after Face ID or a fingerprint. It is there as long as one of the
/// customer's phones uses it.
/// </summary>
internal sealed class Passkey
{
    public required Guid Id { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>A keyed hash of what the phone calls its key. It keeps two customers from having the same one.</summary>
    public required string CredentialHash { get; init; }

    /// <summary>
    /// Everything about the key, encrypted for exactly this row and this customer. This decides, so a row that somebody
    /// planted, copied or changed counts for nothing (<see cref="CustomerStore"/>).
    /// </summary>
    public required EncryptedText Data { get; set; }

    /// <summary>Where the data belongs, for <see cref="PersonalDataEncryption"/>.</summary>
    public string DataPlace => $"accounts.passkeys.data/{Id}/{CustomerId}";

    internal sealed class Configuration : IEntityTypeConfiguration<Passkey>
    {
        public void Configure(EntityTypeBuilder<Passkey> builder)
        {
            // Chosen before the row exists, because the encrypted data is bound to it.
            builder.Property(passkey => passkey.Id).ValueGeneratedNever();
            builder.Property(passkey => passkey.Data).HasConversion(EncryptedText.Column);
            builder.Ignore(passkey => passkey.DataPlace);
            builder.HasIndex(passkey => passkey.CredentialHash).IsUnique();
            builder.HasOne<Customer>().WithMany().HasForeignKey(passkey => passkey.CustomerId);
        }
    }
}
