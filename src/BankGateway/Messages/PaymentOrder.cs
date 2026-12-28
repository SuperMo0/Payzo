using System.Text.Json;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;

namespace BankGateway.Messages;

/// <summary>A partner's instruction to pay, as it stands in its message.</summary>
/// <param name="MessageId">The number of the ISO message. A repeat has another one.</param>
/// <param name="EndToEndId">The partner's reference. It says which payment this is.</param>
/// <param name="Uetr">The second reference, which goes along from bank to bank.</param>
internal sealed record PaymentInstruction(
    string MessageId, string EndToEndId, Guid Uetr, string FromBank, string FromAccount, string ToBank, string ToAccount, decimal Amount, string Currency)
{
    /// <summary>Whether it is the same payment. What is new in each message doesn't count.</summary>
    public bool IsSameAs(PaymentInstruction other) => this with { MessageId = other.MessageId } == other;
}

/// <summary>
/// An instruction that the gateway has seen. It is written down before anything happens with it, so the gateway never says
/// that it doesn't know about money that is about to move. It stays for good.
/// </summary>
internal sealed record PaymentOrder
{
    public required string Partner { get; init; }

    /// <summary>The partner's <see cref="PaymentInstruction.EndToEndId"/>.</summary>
    public required string Reference { get; init; }

    /// <summary>The <see cref="PaymentInstruction"/>, encrypted, because it has two account numbers and an amount.</summary>
    public required string Instruction { get; init; }

    /// <summary>
    /// Until when the bank may start on it, by the last message that asked for it. When that is over and nothing was booked,
    /// nothing ever will be.
    /// </summary>
    public required DateTimeOffset CountsUntil { get; init; }

    /// <summary>
    /// How many calls to the core system haven't come back with an answer. The order may still be waiting there, so while it
    /// is more than none, nothing but the time ends this payment.
    /// </summary>
    public int OpenCalls { get; init; }

    /// <summary>
    /// Whether it was in the bank's books once. The core system may forget it after 90 days. The gateway doesn't, so it never says
    /// "refused" about money that has moved, and never lets the same order move it again.
    /// </summary>
    public bool WasBooked { get; init; }

    /// <summary>
    /// Whether the bank has said that the money got into the recipient's account. That is final, so the gateway goes on saying it,
    /// also when the money has come back or the core system has forgotten the payment.
    /// </summary>
    public bool HasArrived { get; init; }

    /// <summary>
    /// Whether all of the money came back, and the bank had never said that it arrived. That was called refused, which is just as final. A
    /// payment never has both.
    /// </summary>
    public bool CameBack { get; init; }

    /// <summary>Why it was refused: a reason from ISO's list. Then it stays refused, however often it comes again.</summary>
    public string? Refusal { get; init; }

    public required DateTimeOffset ReceivedAt { get; init; }

    /// <summary>
    /// When the gateway looks again what has happened to the payment, to tell the partner (<see cref="News.PaymentNews"/>). Null if nobody has to look:
    /// the payment has its last answer, or the partner wants no messages.
    /// </summary>
    public DateTimeOffset? LookAt { get; init; }

    private static IDataProtector ProtectorOf(IDataProtectionProvider protection, string partner, string reference) =>
        protection.CreateProtector("bank-gateway.payment-orders", partner, reference);

    public static string Protect(IDataProtectionProvider protection, string partner, PaymentInstruction instruction) =>
        ProtectorOf(protection, partner, instruction.EndToEndId).Protect(JsonSerializer.Serialize(instruction));

    public PaymentInstruction Open(IDataProtectionProvider protection) =>
        JsonSerializer.Deserialize<PaymentInstruction>(ProtectorOf(protection, Partner, Reference).Unprotect(Instruction))!;
}
