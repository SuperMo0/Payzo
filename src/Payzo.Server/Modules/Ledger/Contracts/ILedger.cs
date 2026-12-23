using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Modules.Admin.Contracts;

namespace Payzo.Server.Modules.Ledger.Contracts;

/// <summary>
/// The books of every payment. Each step that changes something adds one entry, whose lines add up to zero, and nothing is
/// ever changed. docs/adr/0005-payments-and-ledger.md has the accounts and an example of every step.
/// </summary>
internal interface ILedger
{
    /// <summary>Adds the entry of a step, together with a record in the audit log that repeats its lines.</summary>
    /// <param name="transaction">The database of the module that takes the step. It has to be inside a transaction.</param>
    /// <param name="payment">The same at every step.</param>
    /// <param name="who">Whoever decided on this step.</param>
    /// <returns>False if there was nothing to add: a payment can become settled again, and its money leaves only once.</returns>
    /// <exception cref="InvalidOperationException">The step can't come now, for example after the payment's ending.</exception>
    Task<bool> AddAsync(DatabaseFacade transaction, LedgerPayment payment, LedgerStep step, AuditActor who, CancellationToken cancellationToken);
}

/// <summary>What the ledger has to know about a payment.</summary>
/// <param name="PayerBank">Where the money leaves, by the bank's id in the settings.</param>
/// <param name="RecipientBank">Where it arrives. It can be the same.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Shop">The shop that receives it, with the fee it had agreed to when the payment was made. Null for a person.</param>
internal sealed record LedgerPayment(Guid Id, string PayerBank, string RecipientBank, long Amount, ShopFee? Shop = null);

/// <param name="ShopId">Who owes the fee.</param>
/// <param name="Rate">In hundredths of a percent: 50 is 0.5%.</param>
internal sealed record ShopFee(Guid ShopId, int Rate);

/// <summary>A step of a payment that changes the ledger. Those that change nothing, such as "checking", aren't here.</summary>
/// <param name="Name">How it is stored.</param>
internal abstract record LedgerStep(string Name)
{
    /// <summary>The instruction is on its way to the bank.</summary>
    public sealed record Sending() : LedgerStep("sending");

    /// <summary>The money has left the payer's bank, and nobody has said that it arrived.</summary>
    public sealed record Settled() : LedgerStep("settled");

    /// <summary>The money is in the other account.</summary>
    public sealed record Completed() : LedgerStep("completed");

    /// <summary>No money has left the account.</summary>
    public sealed record Refused() : LedgerStep("refused");

    /// <summary>The money left, and all of it came back.</summary>
    public sealed record Returned() : LedgerStep("returned");

    /// <summary>The money left, and not all of it arrived or came back. Only staff can say that.</summary>
    /// <param name="AmountBack">In hundredths. Zero if nothing did.</param>
    public sealed record Stopped(long AmountBack) : LedgerStep("stopped");

    /// <summary>The money arrived after all, once the payment had already been stopped.</summary>
    public sealed record Arrived() : LedgerStep("arrived");

    /// <summary>The payer's bank says that money came back after the payment had ended.</summary>
    /// <param name="BankReference">The bank's own reference for this line. Each counts once.</param>
    /// <param name="RecipientBankTellsUs">
    /// Whether the recipient's bank can say that the same money left there. If so, that half waits for its word
    /// (<see cref="LeftAgain"/>). If not, both halves are booked at once.
    /// </param>
    public sealed record CameBack(string BankReference, long Amount, bool RecipientBankTellsUs) : LedgerStep(RecipientBankTellsUs ? "came-back" : "came-back-whole");

    /// <summary>The recipient's bank says that the money, which came back at the payer's, has left there.</summary>
    /// <param name="BankReference">The recipient's bank has one of its own for this line.</param>
    public sealed record LeftAgain(string BankReference, long Amount) : LedgerStep("left-again");
}
