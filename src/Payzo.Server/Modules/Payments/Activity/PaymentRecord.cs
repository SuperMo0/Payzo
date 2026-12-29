using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>
/// What one of the two people sees of a payment. Each side has its own row, which only that person can see. It has nothing about the other one's bank, except
/// for a payer who has typed the bank and the number (<see cref="ToBank"/>): they know them already. It keeps its own copy of everything, so it stays readable
/// after an account was removed.
/// </summary>
internal sealed class PaymentRecord
{
    /// <summary>In the order in which they were made.</summary>
    public required Guid Id { get; init; }

    /// <summary>Whose record it is.</summary>
    public required Guid CustomerId { get; init; }

    public required Guid PaymentId { get; init; }

    /// <summary>What people call the payment's number. Their bank knows the payment by it too.</summary>
    public string Number => PaymentId.ToString("N");

    public required bool IsIncoming { get; init; }

    /// <summary>
    /// The other person, by the name that their bank gave. It is never empty: if the bank told none, the end of the number stands here, such as "•••• 4417"
    /// (<see cref="NameIsChecked"/>). So an app, a server and a worker that know nothing of such payments still have something to say.
    /// </summary>
    public required EncryptedText Person { get; init; }

    public required EncryptedText? Note { get; init; }

    /// <summary>This person's own bank, and the end of their account's number.</summary>
    public required string Bank { get; init; }

    public required EncryptedText AccountEnding { get; init; }

    /// <summary>
    /// Who paid, for what is shown about them as it is today, such as their Payzo name. Only on what came in. No release writes it yet (#38).
    /// </summary>
    public Guid? PayerId { get; init; }

    /// <summary>
    /// The bank and the end of the number of the account that got the money. Only for a payer who has typed them: nobody else sees anything about the other
    /// one's bank. No release writes them yet (#38).
    /// </summary>
    public string? ToBank { get; init; }

    public EncryptedText? ToAccountEnding { get; init; }

    /// <summary>
    /// Whether a bank has said that <see cref="Person"/> is the name. If not, whoever shows it says so. No release writes "false" yet (#38).
    /// </summary>
    public bool NameIsChecked { get; init; } = true;

    public required long Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>What this person paid on top.</summary>
    public required long Fee { get; init; }

    public required PaymentState State { get; init; }

    public required PaymentReason? Reason { get; init; }

    /// <summary>When the payer approved it.</summary>
    public required DateTimeOffset ApprovedAt { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }

    /// <summary>When the money left the payer's account, by the bank's books.</summary>
    public required DateTimeOffset? LeftAt { get; init; }

    /// <summary>When it came back, the last time, and how much did in all. With <see cref="MoneyBack"/> for each part, if that was after the end.</summary>
    public DateTimeOffset? BackAt { get; init; }

    public long? AmountBack { get; init; }

    /// <summary>Over everything here that never changes (<see cref="Seals"/>). Without it nobody sees this.</summary>
    public string Seal { get; set; } = "";

    /// <summary>The condition of <see cref="GetArrivals.LastArrivals"/>, for its index.</summary>
    private const string IsArrival = "state = 'returned' or (is_incoming and state in ('settled', 'completed'))";

    internal sealed class Configuration : IEntityTypeConfiguration<PaymentRecord>
    {
        public void Configure(EntityTypeBuilder<PaymentRecord> builder)
        {
            builder.ToTable("records", table =>
            {
                table.HasCheckConstraint("ck_records_amount", "amount > 0 and fee >= 0 and amount_back between 0 and amount");
                table.HasCheckConstraint("ck_records_currency", "currency = 'SYP'");
                table.HasCheckConstraint("ck_records_state", PaymentStates.OneOfThem);
            });
            builder.Property(record => record.Id).ValueGeneratedNever();
            builder.Ignore(record => record.Number);
            builder.Property(record => record.Person).HasConversion(EncryptedText.Column);
            builder.Property(record => record.Note).HasConversion(EncryptedText.Column);
            builder.Property(record => record.AccountEnding).HasConversion(EncryptedText.Column);
            builder.Property(record => record.ToAccountEnding).HasConversion(EncryptedText.Column);
            builder.Property(record => record.NameIsChecked).HasDefaultValue(true);
            builder.Property(record => record.State).HasConversion(state => state.ToText(), text => PaymentStates.Read(text));
            builder.Property(record => record.Reason).HasConversion<string>();
            builder.HasIndex(record => new { record.CustomerId, record.PaymentId }).IsUnique();
            builder.HasIndex(record => new { record.CustomerId, record.Id });
            builder.HasIndex(record => new { record.CustomerId, record.ChangedAt }).HasFilter(IsArrival);
        }
    }
}
