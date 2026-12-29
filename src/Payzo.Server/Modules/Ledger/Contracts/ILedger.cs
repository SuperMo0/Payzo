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

    /// <summary>
    /// Books money that moved after the payment's end, as its two banks show it now. Only this says what fits, because only the ledger knows what is booked:
    /// each of a bank's references counts once, however often and by however many copies of the server it is brought here, and never more comes back than is
    /// left. Nothing here is an error, because a bank can show anything.
    /// </summary>
    /// <param name="moves">All that the two banks show, in any order. The payer's bank counts first: the other half follows from its word.</param>
    /// <inheritdoc cref="AddAsync" path="/param[@name='transaction' or @name='payment' or @name='who']"/>
    Task<MovedMoney> AddMovedAsync(DatabaseFacade transaction, LedgerPayment payment, IReadOnlyList<LedgerStep.Moved> moves, AuditActor who, CancellationToken cancellationToken);
}

/// <summary>What became of money that moved after a payment's end.</summary>
/// <param name="Added">What is booked now, for the first time, in this order.</param>
/// <param name="DoNotFit">More than is left, or a reference that stands for something else already. It isn't booked, and people have to look at it.</param>
/// <param name="TooEarly">What the recipient's bank shows, and the payer's hasn't shown yet. It isn't booked before that.</param>
/// <param name="WaitsSince">
/// The other way round: when the oldest money was booked that is back at the payer's bank, and of which the recipient's hasn't shown that it left. Null if there
/// is none.
/// </param>
internal sealed record MovedMoney(
    IReadOnlyList<LedgerStep.Moved> Added, IReadOnlyList<LedgerStep.Moved> DoNotFit, IReadOnlyList<LedgerStep.Moved> TooEarly, DateTimeOffset? WaitsSince);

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

    /// <summary>Money that moved after the payment's end, on the word of a bank.</summary>
    /// <param name="BankReference">The bank's own reference for this line. Each counts once.</param>
    /// <param name="Amount">In hundredths of a lira.</param>
    public abstract record Moved(string Name, string BankReference, long Amount) : LedgerStep(Name);

    /// <summary>The payer's bank says that money came back after the payment had ended.</summary>
    /// <param name="RecipientBankTellsUs">
    /// Whether the recipient's bank can say that the same money left there. If so, that half waits for its word
    /// (<see cref="LeftAgain"/>). If not, both halves are booked at once.
    /// </param>
    public sealed record CameBack(string BankReference, long Amount, bool RecipientBankTellsUs) : Moved(RecipientBankTellsUs ? "came-back" : "came-back-whole", BankReference, Amount);

    /// <summary>The recipient's bank says that the money, which came back at the payer's, has left there.</summary>
    /// <param name="BankReference">The recipient's bank has one of its own for this line.</param>
    public sealed record LeftAgain(string BankReference, long Amount) : Moved("left-again", BankReference, Amount);
}
