using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Modules.Payments.Repeats;

namespace Payzo.Server.Modules.Payments.Intents;

/// <summary>What the payer wants.</summary>
/// <param name="Amount">In hundredths of a lira.</param>
internal sealed record WantedPayment(PaymentAccount From, Recipient To, long Amount, string? Note);

/// <summary>An intent of the current customer, and what has become of it.</summary>
/// <param name="PaymentId">The payment, once it is approved.</param>
/// <param name="Same">Another payment of the same amount to the same person, if it matters.</param>
/// <param name="Limit">How much they can send now.</param>
internal sealed record IntentState(OpenIntent Intent, Guid? PaymentId, SamePayment? Same, SendingLimit Limit);

/// <summary>Keeps what was prepared and shown.</summary>
internal sealed partial class IntentStore(
    PaymentsDbContext database, CurrentCustomer customer, Seals seals, IPaymentAccounts accounts, Records records, SendingLimits limits, IOptions<PaymentsSettings> settings,
    TimeProvider time, PaymentLog log, ILogger<IntentStore> logger)
{
    /// <summary>Between people nothing is taken. A shop pays its fee itself, at the end of the month.</summary>
    private const long FeeBetweenPeople = 0;

    public const string Currency = "SYP";

    /// <summary>One that nobody approved is kept for a day, so that the app can still say what became of it.</summary>
    private static readonly TimeSpan KeptUnused = TimeSpan.FromDays(1);

    /// <summary>
    /// Prepares a payment. A check of the recipient, such as a sanctions list, belongs here, and its result into the row and
    /// under the seal (docs/adr/0005-payments-and-ledger.md). There is none yet. Real money can't start without it
    /// (docs/spec.md).
    /// </summary>
    /// <returns>What to answer.</returns>
    public async Task<IResult> MakeAsync(WantedPayment wanted, Turns.Turn turn, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.TakeTurnAsync(customer.Id, cancellationToken); // so that no payment is being saved that this one doesn't see
        var (id, now) = (Guid.CreateVersion7(), Seals.Moment(time.GetUtcNow()));
        var intent = new Intent
        {
            Id = id,
            CustomerId = customer.Id,
            FromAccountId = wanted.From.Id,
            FromBank = wanted.From.Bank,
            FromAccount = Encrypt(wanted.From.Number, "from_account"),
            RecipientId = wanted.To.CustomerId,
            ToBank = wanted.To.Account.Bank,
            ToAccount = Encrypt(wanted.To.Account.Number, "to_account"),
            RecipientName = Encrypt(wanted.To.Name, "recipient_name"),
            NameIsChecked = wanted.To.Account.NameIsChecked,
            Note = wanted.Note is { } note ? Encrypt(note, "note") : null,
            Amount = wanted.Amount,
            Currency = Currency,
            Fee = FeeBetweenPeople,
            MadeAt = now,
            ExpiresAt = now + Intent.Lasts,
        };
        var open = seals.Seal(intent, wanted.From.Number, wanted.To.Account.Number, wanted.To.Name, wanted.Note);
        if (await database.UnderwayOf(customer.Id).CountAsync(cancellationToken) >= settings.Value.MostUnderway)
        {
            return PaymentProblems.TooManyUnderway; // so that nobody types a PIN in vain. Approving looks again
        }

        var limit = await limits.FindAsync(now, intent.NameIsChecked, cancellationToken);
        if (intent.Amount > limit.Left)
        {
            log.OverLimit(limit.Kind, at: "intent");
            return PaymentProblems.OverLimit(limit); // for the same reason
        }

        await database.Intents.Where(old => old.ExpiresAt < now - KeptUnused && !database.Payments.Any(payment => payment.IntentId == old.Id)).ExecuteDeleteAsync(cancellationToken);
        database.Add(intent);
        await database.SaveChangesAsync(cancellationToken);
        var state = new IntentState(open, PaymentId: null, await FindSameAsync(intent, cancellationToken), limit);
        if (await turn.KeepAsync(StatusCodes.Status201Created, ToResponse(state), cancellationToken) is not { } answer)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return await turn.AgainAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return answer;

        Security.EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "intents", column, id, customer.Id);
    }

    /// <summary>An intent of the current customer.</summary>
    /// <returns>Null if there is none, also if somebody has changed it in the database.</returns>
    public async Task<IntentState?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var intent = await database.Intents.AsNoTracking().SingleOrDefaultAsync(intent => intent.Id == id, cancellationToken);
        if (intent is null)
        {
            return null;
        }

        if (!seals.TryOpen(intent, out var open))
        {
            NotOurs(id);
            return null;
        }

        var payment = await database.Payments.Where(payment => payment.IntentId == id).Select(payment => (Guid?)payment.Id).SingleOrDefaultAsync(cancellationToken);
        return new(
            open, payment, payment is null ? await FindSameAsync(intent, cancellationToken) : null, await limits.FindAsync(time.GetUtcNow(), intent.NameIsChecked, cancellationToken));
    }

    public IntentResponse ToResponse(IntentState state)
    {
        var (intent, row) = (state.Intent, state.Intent.Row);
        return new(
            row.Id, row.Amount, row.Currency, row.Fee, intent.RecipientName, new(accounts.NameOf(row.FromBank), EndingOf(intent.From.Number)), intent.Note, row.ExpiresAt,
            state.PaymentId, state.Same, state.Limit);
    }

    /// <summary>The last four digits of an account's number. People know their account by them.</summary>
    public static string EndingOf(string number) => number[^Math.Min(4, number.Length)..];

    [LoggerMessage(LogLevel.Error, "The payment intent {IntentId} has no good seal, so nobody can approve it. Somebody made or changed it in the database.")]
    private partial void NotOurs(Guid intentId);

    /// <summary>
    /// The app stops somebody from paying the same twice while the first payment is on its way, and asks first once it has left
    /// the bank, or has arrived a moment ago. The one that says the most counts: one on its way, then one that was approved after this
    /// intent was made, because nobody has asked about that, and then one that nobody has confirmed.
    /// </summary>
    private async Task<SamePayment?> FindSameAsync(Intent intent, CancellationToken cancellationToken)
    {
        var aMomentAgo = time.GetUtcNow() - settings.Value.AskAgainFor;
        var found = await (
            from payment in database.PaymentsOf(customer.Id)
            join record in database.Records on payment.Id equals record.PaymentId
            where payment.RecipientId == intent.RecipientId && payment.Amount == intent.Amount
                && (payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled
                    || (payment.State == PaymentState.Completed && (record.ChangedAt > aMomentAgo || payment.ApprovedAt >= intent.MadeAt)))
            orderby payment.State == PaymentState.Completed || payment.State == PaymentState.Settled, payment.ApprovedAt < intent.MadeAt,
                payment.State == PaymentState.Completed, payment.Id descending
            select record).AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return found is not null && await records.FindAsync(found.PaymentId, cancellationToken) is { } same
            ? new(same, MayPayAgain: same.State is PaymentState.Settled or PaymentState.Completed, WasPaidSince: found.ApprovedAt <= intent.ExpiresAt)
            : null;
    }
}
