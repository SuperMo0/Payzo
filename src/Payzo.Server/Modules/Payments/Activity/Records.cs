using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>A payment as one of the two people sees it.</summary>
/// <param name="Number">What people call the payment's number. Their bank knows the payment by it too.</param>
/// <param name="Direction">Whether the money went out or came in.</param>
/// <param name="Reason">Why it was refused or came back. Only the payer reads that.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths. Only the payer sees it.</param>
/// <param name="Account">This person's own account. Nobody sees the other one's.</param>
/// <param name="At">When it was approved.</param>
/// <param name="ChangedAt">When its state last changed, or when money of it last went back.</param>
/// <param name="LeftAt">When the money left the payer's account. Null as long as nobody knows that it did.</param>
/// <param name="BackAt">When it came back, and the last time if it came back in parts. For the recipient of a completed one: when it left their account.</param>
/// <param name="AmountBack">
/// How much of it came back in all, in hundredths. Null if nothing did. A completed payment can have this too: then the money had arrived, and a part or all
/// of it went back later. Each of the two people sees what has moved in their own account.
/// </param>
/// <param name="UsuallyBy">Only while it is settled: when the money is usually in the other account. Null if nobody knows.</param>
/// <param name="IsOverdue">Only while it is settled: whether it takes longer than usual. Then nobody knows whether it arrived.</param>
/// <param name="IsReported">Whether it takes so long, or is so strange, that people have to look at it. Only the payer reads that.</param>
internal record PaymentResponse(
    Guid Id, string Number, PaymentDirection Direction, PaymentState State, PaymentReason? Reason, string Person, long Amount, string Currency, long? Fee, string? Note,
    IntentAccount Account, DateTimeOffset At, DateTimeOffset ChangedAt, DateTimeOffset? LeftAt, DateTimeOffset? BackAt, long? AmountBack, DateTimeOffset? UsuallyBy,
    bool IsOverdue, bool IsReported)
{
    /// <summary>Never a name or a note, so they can't end up in a log by accident.</summary>
    public sealed override string ToString() => $"{Id} {State}";
}

/// <summary>A payment on its own page, with what its receipt needs too.</summary>
/// <param name="Payer">
/// The full name of whoever paid, as the recipient sees it: that of the account that the money came from, also after the account was
/// removed. Null if somebody has changed or deleted the payment in the database. Then there is no receipt.
/// </param>
internal sealed record PaymentDetails(
    Guid Id, string Number, PaymentDirection Direction, PaymentState State, PaymentReason? Reason, string Person, long Amount, string Currency, long? Fee, string? Note,
    IntentAccount Account, DateTimeOffset At, DateTimeOffset ChangedAt, DateTimeOffset? LeftAt, DateTimeOffset? BackAt, long? AmountBack, DateTimeOffset? UsuallyBy,
    bool IsOverdue, bool IsReported, string? Payer)
    : PaymentResponse(
        Id, Number, Direction, State, Reason, Person, Amount, Currency, Fee, Note, Account, At, ChangedAt, LeftAt, BackAt, AmountBack, UsuallyBy, IsOverdue, IsReported)
{
    public static PaymentDetails Of(PaymentResponse seen, string? payer) => new(
        seen.Id, seen.Number, seen.Direction, seen.State, seen.Reason, seen.Person, seen.Amount, seen.Currency, seen.Fee, seen.Note, seen.Account, seen.At, seen.ChangedAt,
        seen.LeftAt, seen.BackAt, seen.AmountBack, seen.UsuallyBy, seen.IsOverdue, seen.IsReported, payer);
}

internal enum PaymentDirection
{
    Out,
    In,
}

/// <summary>Writes what each side sees, and reads it again.</summary>
internal sealed class Records(PaymentsDbContext database, Seals seals, IPaymentAccounts accounts, IBankPayments banks, PaymentLog log, TimeProvider time)
{
    public OpenRecord ForPayer(OpenPayment payment, string recipientName) =>
        New(payment, payment.Row.CustomerId, isIncoming: false, recipientName, payment.From, payment.Row.Fee, payment.Row.State, leftAt: null);

    public OpenRecord ForRecipient(OpenPayment payment, Guid recipient, PaymentState state, DateTimeOffset? leftAt) =>
        New(payment, recipient, isIncoming: true, payment.PayerName, payment.To, fee: 0, state, leftAt);

    /// <summary>
    /// For records that were read in the current transaction. One that somebody has made or changed in the database is left out: it
    /// is better to see nothing than a wrong amount.
    /// </summary>
    public async Task<IReadOnlyList<PaymentResponse>> ToResponsesAsync(IReadOnlyList<PaymentRecord> records, CancellationToken cancellationToken)
    {
        var open = records.Where(record => !record.State.IsEnding()).Select(record => record.PaymentId).ToList();
        var reported = open is [] ? [] : await database.Reports.Where(report => open.Contains(report.PaymentId)).Select(report => report.PaymentId).Distinct().ToListAsync(cancellationToken);
        return [.. Open(records).Select(record => ToResponse(record, reported.Contains(record.Row.PaymentId)))];
    }

    /// <summary>What the current customer sees of a payment, in the current transaction.</summary>
    /// <returns>Null if they have no such payment, also if somebody has changed this in the database.</returns>
    public async Task<PaymentResponse?> FindAsync(Guid payment, CancellationToken cancellationToken) =>
        await database.Records.AsNoTracking().SingleOrDefaultAsync(record => record.PaymentId == payment, cancellationToken) is { } record
            ? (await ToResponsesAsync([record], cancellationToken)).SingleOrDefault()
            : null;

    /// <summary>The same, with the name of the payer.</summary>
    public async Task<PaymentDetails?> FindDetailsAsync(Guid payment, CancellationToken cancellationToken)
    {
        if (await FindAsync(payment, cancellationToken) is not { } seen)
        {
            return null;
        }

        return PaymentDetails.Of(seen, seen.Direction == PaymentDirection.In ? seen.Person : await FindPayerAsync());

        // Only the payer can read this row.
        async Task<string?> FindPayerAsync()
        {
            if (await database.Payments.AsNoTracking().SingleOrDefaultAsync(one => one.Id == payment, cancellationToken) is not { } row)
            {
                log.PaymentGone(payment);
                return null;
            }

            if (seals.TryOpen(row, out var open))
            {
                return open.PayerName;
            }

            log.PayerNotShown(payment);
            return null;
        }
    }

    /// <summary>Leaves out those without a good seal, and tells the operator.</summary>
    public IEnumerable<OpenRecord> Open(IEnumerable<PaymentRecord> records)
    {
        foreach (var record in records)
        {
            if (seals.TryOpen(record, out var open))
            {
                yield return open;
            }
            else
            {
                log.RecordNotShown(record.PaymentId, record.Id);
            }
        }
    }

    public PaymentResponse ToResponse(OpenRecord open, bool isReported = false)
    {
        var record = open.Row;
        // By this person's own bank. The other one's would be a hint at which one it is.
        var times = banks.TimesOf(record.Bank);
        var settledAt = record.State == PaymentState.Settled ? record.LeftAt : null;
        return new(
            record.PaymentId, record.Number, record.IsIncoming ? PaymentDirection.In : PaymentDirection.Out, record.State,
            record.IsIncoming ? null : record.Reason, // it could say something about the payer
            open.Person, record.Amount,
            record.Currency, record.IsIncoming ? null : record.Fee, open.Note,
            new(accounts.NameOf(record.Bank), open.AccountEnding), record.ApprovedAt, record.ChangedAt, record.LeftAt, record.BackAt, record.AmountBack,
            settledAt + times.UsuallyArrivesWithin, settledAt + times.NormalFor <= time.GetUtcNow(), isReported);
    }

    private OpenRecord New(OpenPayment payment, Guid customer, bool isIncoming, string person, AccountAtBank own, long fee, PaymentState state, DateTimeOffset? leftAt)
    {
        var (id, ending) = (Guid.CreateVersion7(), IntentStore.EndingOf(own.Number));
        var record = new PaymentRecord
        {
            Id = id,
            CustomerId = customer,
            PaymentId = payment.Row.Id,
            IsIncoming = isIncoming,
            Person = Encrypt(person, "person"),
            Note = payment.Note is { } note ? Encrypt(note, "note") : null,
            Bank = own.Bank,
            AccountEnding = Encrypt(ending, "account_ending"),
            Amount = payment.Row.Amount,
            Currency = payment.Row.Currency,
            Fee = fee,
            State = state,
            Reason = null,
            ApprovedAt = payment.Row.ApprovedAt,
            ChangedAt = Seals.Moment(time.GetUtcNow()),
            LeftAt = leftAt,
        };
        return seals.Seal(record, person, payment.Note, ending);

        EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "records", column, id, customer);
    }
}
