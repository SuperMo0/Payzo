using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Payments.Paying;

/// <summary>
/// A line in the books of a bank for a payment that has ended, as the bank said it in its answer to our own question. Never from a message that a
/// bank has sent by itself: that only makes Payzo ask (ADR 0005). So people hear of each line once, and a message about one that is here already
/// asks nothing. That a line is here doesn't say that it is booked: only the ledger knows that. Rows are only ever added.
/// </summary>
internal sealed class PaymentLine
{
    public required Guid PaymentId { get; init; }

    /// <summary>In whose account it is, and so which of the two banks has said it.</summary>
    public required PaymentSide Side { get; init; }

    /// <summary>The bank's own reference, the same in every answer.</summary>
    public required string Reference { get; init; }

    /// <summary>In hundredths of a lira. Plus is into the account, minus is out of it.</summary>
    public required long Amount { get; init; }

    /// <summary>The payer.</summary>
    public required Guid CustomerId { get; init; }

    public required DateTimeOffset SeenAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<PaymentLine>
    {
        public void Configure(EntityTypeBuilder<PaymentLine> builder)
        {
            builder.ToTable("lines");
            builder.HasKey(line => new { line.PaymentId, line.Side, line.Reference });
            builder.Property(line => line.Side).HasConversion<string>();
            builder.HasOne<Payment>().WithMany().HasForeignKey(line => line.PaymentId).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(line => line.CustomerId);
        }
    }
}
