using Payzo.Server.Events;

namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>
/// A part of a completed payment went back, and is booked for one of its two people. It is saved together with that. The payment stays "completed", so
/// <see cref="PaymentStepped"/> has no step for it. Each part has an id of its own, by which people are told of it once.
/// </summary>
/// <param name="PaymentId">Which payment. Never whose it is, nor how much it was: an event says nothing about people.</param>
/// <param name="PartId">Which part, and for which of the two: <see cref="IPaymentNews.FindBackAsync"/> has the rest, only for that person.</param>
internal sealed record MoneyCameBack(Guid PaymentId, Guid PartId) : IEvent
{
    public const string Name = "payments.money-back";

    static string IEvent.Topic => Name;
}
