using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Payments.Contracts;

/// <summary>For a bank that says by itself that something happened to a payment.</summary>
internal interface IToldPayments
{
    /// <param name="uetr">The reference that goes from bank to bank.</param>
    /// <returns>Null if Payzo has no such payment. The bank must never hear that.</returns>
    Task<ToldPayment?> FindAsync(Guid uetr, CancellationToken cancellationToken);

    /// <summary>
    /// Sees to it that Payzo soon asks the banks of this payment how it stands. That ends nothing and books nothing: only their answers to that
    /// question count (ADR 0005). All that stays of the message is that a bank knows this payment. Compare the message with the payment first.
    /// </summary>
    /// <param name="lines">What the message says that was booked. Empty if it says something else.</param>
    Task WakeAsync(ToldPayment payment, IReadOnlyList<ToldLine> lines, CancellationToken cancellationToken);
}

/// <param name="Payer">The customer whose payment it is.</param>
/// <param name="Order">What Payzo has ordered.</param>
internal sealed record ToldPayment(Guid Payer, PaymentOrder Order);

/// <summary>A line that a bank says it has booked. Nobody has asked it, so it is only a hint.</summary>
/// <param name="Side">In whose account.</param>
/// <param name="Reference">The bank's own reference for it.</param>
/// <param name="Amount">In hundredths of a lira. Plus is into the account, minus is out of it.</param>
internal readonly record struct ToldLine(PaymentSide Side, string Reference, long Amount);
