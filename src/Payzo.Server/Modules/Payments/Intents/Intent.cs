using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Intents;

/// <summary>
/// A payment that has been prepared and shown, but not approved. It never changes: whoever wants another amount or recipient
/// makes a new one. So what the person approves is what they saw (<see cref="Seals"/>).
/// </summary>
internal sealed class Intent
{
    /// <summary>How long somebody has to read it and to approve.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(2);

    public required Guid Id { get; init; }

    /// <summary>The payer.</summary>
    public required Guid CustomerId { get; init; }

    /// <summary>The linked account to pay from. The account can be removed, so its bank and number stand here too.</summary>
    public required Guid FromAccountId { get; init; }

    public required string FromBank { get; init; }

    public required EncryptedText FromAccount { get; init; }

    /// <summary>
    /// The customer who gets the money. Null if the payer has typed the number of an account (<see cref="ToAccountLookup"/>): whether that belongs to a
    /// customer, an intent never says.
    /// </summary>
    public required Guid? RecipientId { get; init; }

    public required string ToBank { get; init; }

    public required EncryptedText ToAccount { get; init; }

    /// <summary>Only if the payer has typed the number of the account, as in <see cref="Paying.Payment.ToAccountLookup"/>. No release makes one yet (#38).</summary>
    public string? ToAccountLookup { get; init; }

    /// <summary>The name that the payer saw.</summary>
    public required EncryptedText RecipientName { get; init; }

    /// <summary>Whether a bank has said that this is the name. If not, less can be sent (<see cref="Limits.SendingLimits"/>).</summary>
    public required bool NameIsChecked { get; init; }

    public required EncryptedText? Note { get; init; }

    /// <summary>In hundredths of a lira.</summary>
    public required long Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the payer pays on top. Between people it is nothing.</summary>
    public required long Fee { get; init; }

    public required DateTimeOffset MadeAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Over everything above (<see cref="Seals"/>).</summary>
    public string Seal { get; set; } = "";

    internal sealed class Configuration : IEntityTypeConfiguration<Intent>
    {
        public void Configure(EntityTypeBuilder<Intent> builder)
        {
            builder.ToTable("intents", table =>
            {
                table.HasCheckConstraint("ck_intents_amount", "amount > 0 and fee >= 0");
                table.HasCheckConstraint("ck_intents_currency", "currency = 'SYP'");
                table.HasCheckConstraint("ck_intents_recipient", "recipient_id is not null or to_account_lookup is not null");
            });
            builder.Property(intent => intent.Id).ValueGeneratedNever();
            builder.Property(intent => intent.FromAccount).HasConversion(EncryptedText.Column);
            builder.Property(intent => intent.ToAccount).HasConversion(EncryptedText.Column);
            builder.Property(intent => intent.RecipientName).HasConversion(EncryptedText.Column);
            builder.Property(intent => intent.Note).HasConversion(EncryptedText.Column);
            builder.Property(intent => intent.NameIsChecked).HasDefaultValue(true);
            builder.HasIndex(intent => intent.CustomerId);
        }
    }
}
