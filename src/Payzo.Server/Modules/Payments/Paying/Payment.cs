using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Paying;

/// <summary>
/// An approved intent, and how it stands. This is what the server works with, and it knows both banks. What each of the two
/// people sees is in their own <see cref="Activity.PaymentRecord"/>.
/// </summary>
internal sealed class Payment
{
    /// <summary>Made by us. The bank knows the payment by it (<c>EndToEndId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The payer.</summary>
    public required Guid CustomerId { get; init; }

    /// <summary>
    /// The customer who gets the money, and hears of it. Null if the payer has typed the number of an account that belongs to nobody on Payzo. If it does
    /// belong to somebody, the payer must never learn that (<see cref="ToAccountLookup"/>).
    /// </summary>
    public required Guid? RecipientId { get; init; }

    /// <summary>Each intent becomes one payment at most, and the table's index makes sure of it.</summary>
    public required Guid IntentId { get; init; }

    /// <summary>Goes along from bank to bank. ISO wants a UUID of version 4.</summary>
    public required Guid Uetr { get; init; }

    public required Guid FromAccountId { get; init; }

    public required string FromBank { get; init; }

    public required EncryptedText FromAccount { get; init; }

    public required string ToBank { get; init; }

    public required EncryptedText ToAccount { get; init; }

    /// <summary>
    /// Only if the payer has typed the number of the account: a keyed hash of the payer, the bank and the number. For the payer, that account is whom they
    /// have paid, and not <see cref="RecipientId"/>. So whatever compares two payments of theirs looks here first
    /// (<see cref="PaymentsDbContext.ToSameAs"/>). No release makes one yet (#38).
    /// </summary>
    public string? ToAccountLookup { get; init; }

    /// <summary>Whether a bank has said whose account that is. What goes to others has a limit of its own (<see cref="Limits.SendingLimits"/>).</summary>
    public required bool NameIsChecked { get; init; }

    /// <summary>For the recipient's record, which is made when the money has left.</summary>
    public required EncryptedText PayerName { get; init; }

    public required EncryptedText? Note { get; init; }

    public required long Amount { get; init; }

    public required string Currency { get; init; }

    public required long Fee { get; init; }

    /// <summary>What the payer approved it with. The bank hears it.</summary>
    public required ApprovedWith ApprovedWith { get; init; }

    public required DateTimeOffset ApprovedAt { get; init; }

    /// <summary>
    /// What the phone signed, if it was approved with a passkey, for the order to the bank (<see cref="Accounts.Contracts.SignedApproval"/>). It is there only as
    /// long as the order may have to go out: <see cref="PaymentStore"/> empties it. It isn't under the seal, which stays for good. But the text fits only this row,
    /// and that a passkey was used is under the seal, so a payment without it isn't sent (<see cref="OpenPayment.LacksSignature"/>).
    /// </summary>
    public EncryptedText? SignedApproval { get; init; }

    /// <summary>Says that the server itself saved this, after an approval (<see cref="Seals"/>). Without it nothing is sent.</summary>
    public string Seal { get; set; } = "";

    public required PaymentState State { get; init; }

    /// <summary>When the first instruction went out. From then on, the bank may have moved the money.</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary>
    /// When the payer's bank first showed that it has the instruction. From then on, "I don't know it" from this bank means
    /// nothing any more.
    /// </summary>
    public DateTimeOffset? HeardAt { get; init; }

    /// <summary>
    /// When Payzo first heard that it may not use the account any more. It explains a refusal, and is never the reason for one:
    /// nobody has signed it.
    /// </summary>
    public DateTimeOffset? ForbiddenAt { get; init; }

    /// <summary>When the money left, if the payment was settled before it ended. Then it can't be refused any more.</summary>
    public DateTimeOffset? LeftAt { get; init; }

    /// <summary>When somebody has to take care of it next. While a copy of the server does, this is a little ahead.</summary>
    public required DateTimeOffset NextAt { get; init; }

    /// <summary>
    /// When a bank last said by itself that something happened to it, as long as nobody has asked the banks since. No two messages have the
    /// same moment here, so whoever has asked can tell whether another one came meanwhile. For a payment that has ended, it is what makes anybody ask at all. So
    /// it also stands here without a message, and stays, as long as only one bank has shown money that went back.
    /// </summary>
    public DateTimeOffset? ToldAt { get; init; }

    /// <summary>
    /// When one of its two banks first said something about it by itself. That stays for good. A bank can know a payment only if the payer's bank got it,
    /// so from then on, "I don't know it" doesn't prove any more that it never did. It proves nothing else: the bank's answer still has to say how it stands.
    /// </summary>
    public DateTimeOffset? FirstToldAt { get; init; }

    /// <summary>
    /// Until then no message makes anybody ask: while a copy of the server takes care of the payment, and for a moment after it has asked.
    /// </summary>
    public DateTimeOffset? QuietUntil { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Payment>
    {
        public void Configure(EntityTypeBuilder<Payment> builder)
        {
            builder.ToTable("payments", table =>
            {
                table.HasCheckConstraint("ck_payments_amount", "amount > 0 and fee >= 0");
                table.HasCheckConstraint("ck_payments_currency", "currency = 'SYP'");
                table.HasCheckConstraint("ck_payments_recipient", "recipient_id is not null or to_account_lookup is not null");
                table.HasCheckConstraint("ck_payments_state", PaymentStates.OneOfThem);
            });
            builder.Property(payment => payment.Id).ValueGeneratedNever();
            builder.Property(payment => payment.FromAccount).HasConversion(EncryptedText.Column);
            builder.Property(payment => payment.ToAccount).HasConversion(EncryptedText.Column);
            builder.Property(payment => payment.PayerName).HasConversion(EncryptedText.Column);
            builder.Property(payment => payment.Note).HasConversion(EncryptedText.Column);
            builder.Property(payment => payment.SignedApproval).HasConversion(EncryptedText.Column);
            builder.Property(payment => payment.NameIsChecked).HasDefaultValue(true);
            builder.Property(payment => payment.ApprovedWith).HasConversion<string>();
            builder.Property(payment => payment.State).HasConversion(state => state.ToText(), text => PaymentStates.Read(text));
            builder.HasOne<Intent>().WithMany().HasForeignKey(payment => payment.IntentId).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(payment => payment.IntentId).IsUnique();
            builder.HasIndex(payment => payment.Uetr).IsUnique();
            builder.HasIndex(payment => new { payment.CustomerId, payment.RecipientId });
            builder.HasIndex(payment => new { payment.CustomerId, payment.ToAccountLookup }).HasFilter("to_account_lookup is not null");
            builder.HasIndex(payment => new { payment.CustomerId, payment.ApprovedAt }); // for the limits of a day and a month
            builder.HasIndex(payment => payment.NextAt).HasFilter(NeedsCare);
        }
    }

    /// <summary>Those that somebody still has to take care of: all without an ending, and one with an ending as long as nobody has asked what its bank meant.</summary>
    public const string NeedsCare = "state in ('sending', 'checking', 'settled') or told_at is not null";
}
