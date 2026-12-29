using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>
/// A part of a completed payment that went back, as one of the two people sees it: it came back to the payer, or left the recipient's account again. The
/// payment itself stays "completed", so this row is the piece of news. Whoever tells people about it, on the phone, by email or in the open app, knows it
/// by its id, and so each is told once. The sum is in <see cref="PaymentRecord.AmountBack"/>. Rows are only ever added, together with the entry in the ledger.
/// </summary>
internal sealed class MoneyBack
{
    /// <summary>Roughly in the order in which Payzo booked them: the clocks of two servers aren't quite the same.</summary>
    public required Guid Id { get; init; }

    /// <summary>In whose account it moved, and so who sees this.</summary>
    public required Guid CustomerId { get; init; }

    public required Guid PaymentId { get; init; }

    /// <summary>Of this part, in hundredths of a lira.</summary>
    public required long Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>Why it came back. Only the payer has one: it could say something about the other person.</summary>
    public required PaymentReason? Reason { get; init; }

    /// <summary>When it moved, by the bank's books.</summary>
    public required DateTimeOffset BackAt { get; init; }

    /// <summary>When Payzo booked it.</summary>
    public required DateTimeOffset BookedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<MoneyBack>
    {
        public void Configure(EntityTypeBuilder<MoneyBack> builder)
        {
            builder.ToTable("money_back", table =>
            {
                table.HasCheckConstraint("ck_money_back_amount", "amount > 0");
                table.HasCheckConstraint("ck_money_back_currency", "currency = 'SYP'");
            });
            builder.Property(part => part.Id).ValueGeneratedNever();
            builder.Property(part => part.Reason).HasConversion<string>();
            builder.HasIndex(part => new { part.CustomerId, part.Id }); // an open app asks for the last few
        }
    }
}
