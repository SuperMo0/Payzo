using Payzo.Server.Events;

namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>
/// A payment took a step, or was saved, which is its first. It is saved together with the step. Events can come late, twice and
/// in any order, so whoever hears of one asks <see cref="IPaymentNews"/> how the payment stands now.
/// </summary>
/// <param name="PaymentId">Which payment. Never whose it is: an event says nothing about people.</param>
/// <param name="Step">Which step, in the words of the tables: <see cref="PaymentSteps"/> has those that others need.</param>
internal sealed record PaymentStepped(Guid PaymentId, string Step) : IEvent
{
    public const string Name = "payments.stepped";

    static string IEvent.Topic => Name;
}

/// <summary>What the steps are called. docs/adr/0005-payments-and-ledger.md says what they mean.</summary>
internal static class PaymentSteps
{
    public const string Settled = "settled";
    public const string Completed = "completed";
    public const string Returned = "returned";

    /// <summary>
    /// Completed, and since then money has gone back. It is no step and never in a <see cref="PaymentStepped"/>: whoever hears late that the payment was
    /// completed finds this instead, and <see cref="MoneyCameBack"/> tells the person.
    /// </summary>
    public const string CompletedAndBack = "completed-and-back";
}
