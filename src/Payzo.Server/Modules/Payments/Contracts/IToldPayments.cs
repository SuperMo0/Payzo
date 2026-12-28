using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For a bank that says by itself that something happened to a payment.</summary>
internal interface IToldPayments
{
    /// <summary>
    /// Finds the payment that a bank names, and sees to it that Payzo soon asks its banks how it stands. It ends nothing and books nothing. Only the
    /// banks' answers to that question count (ADR 0005). All that stays of the message is that a bank knows this payment.
    /// </summary>
    /// <param name="uetr">The reference that goes from bank to bank.</param>
    /// <param name="read">
    /// Gets what Payzo has ordered, and says what the message says that was booked: nothing, if it is about something else. It throws if the message
    /// doesn't fit this payment, and then nobody asks.
    /// </param>
    /// <returns>False if Payzo has no such payment. The bank must never hear that.</returns>
    Task<bool> TellAsync(Guid uetr, Func<PaymentOrder, IReadOnlyList<ToldLine>> read, CancellationToken cancellationToken);
}

/// <summary>A line that a bank says it has booked. Nobody has asked it, so it is only a hint.</summary>
/// <param name="Side">In whose account.</param>
/// <param name="Reference">The bank's own reference for it.</param>
/// <param name="Amount">In hundredths of a lira. Plus is into the account, minus is out of it.</param>
internal readonly record struct ToldLine(PaymentSide Side, string Reference, long Amount);
