using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Banks.Keeping;

/// <summary>
/// A message to or from a bank about a payment, kept as proof of who said what. The server can add one and can't read it again: its
/// role in the database sees only <see cref="Sender"/>, <see cref="Number"/> and <see cref="Fingerprint"/>, and it has no key for the
/// rest. docs/adr/0010-kept-messages.md says who has.
/// </summary>
internal sealed class KeptMessage
{
    /// <summary>Who wrote it, as on its envelope (<c>iss</c>): Payzo, or the bank's gateway.</summary>
    public required string Sender { get; init; }

    /// <summary>The number that the sender gave it (<c>jti</c>). Each sender uses one only once.</summary>
    public required string Number { get; init; }

    /// <summary>
    /// A keyed hash of what a bank says. It tells the same message, sent again, from another one with the same number. Null for ours, which
    /// always have a new number.
    /// </summary>
    public required string? Fingerprint { get; init; }

    /// <summary>Through which connection it went, by the id in the settings.</summary>
    public required string Connection { get; init; }

    /// <summary>Such as <c>pain.001.001.09</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The payment that Payzo wrote or asked about. Null if a bank wrote about one that Payzo doesn't know.</summary>
    public required Guid? PaymentId { get; init; }

    /// <summary>Why people have to look at it, if they have to.</summary>
    public required MessageReport? Report { get; init; }

    /// <summary>The public key that fits the signature, in JSON (RFC 7517).</summary>
    public required string CheckedWith { get; init; }

    /// <summary>The signed message, exactly as it was, locked with <see cref="Keys.IBankingKeys.Archive"/> (RFC 7516).</summary>
    public required string Message { get; init; }

    public required DateTimeOffset KeptAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<KeptMessage>
    {
        public void Configure(EntityTypeBuilder<KeptMessage> builder)
        {
            builder.HasKey(message => new { message.Sender, message.Number });
            builder.HasIndex(message => message.PaymentId); // that is how people find them, and how they are deleted one day
            builder.Property(message => message.Report).HasConversion<string>();
            builder.Property(message => message.CheckedWith).HasColumnType("jsonb");
        }
    }
}

/// <summary>What is wrong with a message whose signature is right. The names stand in the database, so they never change.</summary>
internal enum MessageReport
{
    /// <summary>It is about something else than the payment: another account, amount or reference.</summary>
    DoesNotFit,

    /// <summary>It makes no sense.</summary>
    Unreadable,

    /// <summary>It answers our question, and is too old or from the future: somebody's clock is wrong. What it says may still be true.</summary>
    WrongTime,

    /// <summary>It answers another question than the one it came for, or none.</summary>
    AnotherQuestion,

    /// <summary>A bank has sent it by itself, about a payment that isn't one of ours.</summary>
    UnknownPayment,
}
