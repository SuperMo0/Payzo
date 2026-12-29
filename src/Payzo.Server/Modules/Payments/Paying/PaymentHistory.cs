using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Payments.Paying;

/// <summary>One step of a payment. Rows are only ever added.</summary>
internal sealed class PaymentStep
{
    public required Guid Id { get; init; }

    public required Guid PaymentId { get; init; }

    /// <summary>The payer.</summary>
    public required Guid CustomerId { get; init; }

    public required PaymentState State { get; init; }

    public required PaymentReason? Reason { get; init; }

    /// <summary>What the bank wrote, if it was its word: ISO's code and reason.</summary>
    public required string? BankCode { get; init; }

    public required DateTimeOffset At { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<PaymentStep>
    {
        public void Configure(EntityTypeBuilder<PaymentStep> builder)
        {
            builder.ToTable("steps", table => table.HasCheckConstraint("ck_steps_state", PaymentStates.OneOfThem));
            builder.Property(step => step.Id).ValueGeneratedNever();
            builder.Property(step => step.State).HasConversion(state => state.ToText(), text => PaymentStates.Read(text));
            builder.Property(step => step.Reason).HasConversion<string>();
            builder.HasOne<Payment>().WithMany().HasForeignKey(step => step.PaymentId).OnDelete(DeleteBehavior.Restrict);
            builder.HasIndex(step => step.PaymentId);
            builder.HasIndex(step => step.PaymentId, "one_ending").HasDatabaseName("ix_steps_one_ending").IsUnique()
                .HasFilter("state in ('completed', 'refused', 'returned', 'stopped')");
            builder.HasIndex(step => step.CustomerId);
        }
    }
}

/// <summary>
/// Something about a payment that people have to look at. Each reason is reported once for a payment. #48 makes a case of it.
/// </summary>
internal sealed class PaymentReport
{
    public required Guid PaymentId { get; init; }

    public required ReportReason Reason { get; init; }

    /// <summary>The payer.</summary>
    public required Guid CustomerId { get; init; }

    public required DateTimeOffset At { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<PaymentReport>
    {
        public void Configure(EntityTypeBuilder<PaymentReport> builder)
        {
            builder.ToTable("reports");
            builder.HasKey(report => new { report.PaymentId, report.Reason });
            builder.Property(report => report.Reason).HasConversion<string>();
            builder.HasIndex(report => report.CustomerId);
        }
    }
}

internal enum ReportReason
{
    /// <summary>Somebody planted this payment in the database or changed it. It isn't sent, and nothing about it is believed.</summary>
    BadSeal,

    /// <summary>The time of its bank is over, and there is still no clear answer.</summary>
    NoAnswer,

    /// <summary>
    /// The money has left, and isn't in the other account by the usual time. The recipient's bank could say that it is there, and
    /// doesn't.
    /// </summary>
    NotArrived,

    /// <summary>The money is stuck at the bank.</summary>
    Blocked,

    /// <summary>The bank used a code that we don't know.</summary>
    UnknownCode,

    /// <summary>What the bank booked isn't what a payment of this amount looks like.</summary>
    LinesDoNotFit,

    /// <summary>The bank's signed answer is about another account, amount or reference.</summary>
    AnswerDoesNotFit,

    /// <summary>
    /// The bank says something that can't be true together with what it said before, or with how the payment ended: that no money left after it had said
    /// that it did, for example, or that it carries out a payment that it had refused.
    /// </summary>
    Contradiction,

    /// <summary>
    /// Money went back after the payment had ended, and that isn't all right: it is more than was left, for a week only one of the two banks has shown it, or it
    /// came in so many parts that the person hears of no more. What fits is booked.
    /// </summary>
    CameBackAfterTheEnd,

    /// <summary>
    /// A bank said by itself that something happened to a payment that had ended, and then answered no question about it for a week. Payzo
    /// asks again only if a bank says something new.
    /// </summary>
    NoAnswerAfterTheEnd,
}
