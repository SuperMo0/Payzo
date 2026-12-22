using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>A payment as one of the two people sees it.</summary>
/// <param name="Number">What people call the payment's number. Their bank knows the payment by it too.</param>
/// <param name="Direction">Whether the money went out or came in.</param>
/// <param name="Reason">Why it was refused or came back.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths. Only the payer sees it.</param>
/// <param name="Account">This person's own account. Nobody sees the other one's.</param>
/// <param name="At">When it was approved.</param>
/// <param name="ChangedAt">When its state last changed.</param>
/// <param name="LeftAt">When the money left the payer's account. Null as long as nobody knows that it did.</param>
/// <param name="BackAt">When it came back.</param>
/// <param name="AmountBack">How much of it came back, in hundredths. Null if nothing did.</param>
/// <param name="UsuallyBy">Only while it is settled: when the money is usually in the other account. Null if nobody knows.</param>
/// <param name="IsOverdue">Only while it is settled: whether it takes longer than usual. Then nobody knows whether it arrived.</param>
/// <param name="IsReported">Whether it takes so long, or is so strange, that people have to look at it. Only the payer reads that.</param>
internal sealed record PaymentResponse(
    Guid Id, string Number, PaymentDirection Direction, PaymentState State, PaymentReason? Reason, string Person, long Amount, string Currency, long? Fee, string? Note,
    IntentAccount Account, DateTimeOffset At, DateTimeOffset ChangedAt, DateTimeOffset? LeftAt, DateTimeOffset? BackAt, long? AmountBack, DateTimeOffset? UsuallyBy,
    bool IsOverdue, bool IsReported)
{
    /// <summary>Never a name or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} {State}";
}

internal enum PaymentDirection
{
    Out,
    In,
}

/// <summary>Writes what each side sees, and reads it again.</summary>
internal sealed class Records(PaymentsDbContext database, Seals seals, IPaymentAccounts accounts, IBankPayments banks, TimeProvider time)
{
    public PaymentRecord ForPayer(OpenPayment payment, string recipientName) =>
        New(payment, payment.Row.CustomerId, isIncoming: false, recipientName, payment.From, payment.Row.Fee, payment.Row.State, leftAt: null);

    public PaymentRecord ForRecipient(OpenPayment payment, PaymentState state, DateTimeOffset? leftAt) =>
        New(payment, payment.Row.RecipientId, isIncoming: true, payment.PayerName, payment.From, fee: 0, state, leftAt);

    /// <summary>For records that were read in the current transaction.</summary>
    public async Task<IReadOnlyList<PaymentResponse>> ToResponsesAsync(IReadOnlyList<PaymentRecord> records, CancellationToken cancellationToken)
    {
        var open = records.Where(record => !record.State.IsEnding()).Select(record => record.PaymentId).ToList();
        var reported = open is [] ? [] : await database.Reports.Where(report => open.Contains(report.PaymentId)).Select(report => report.PaymentId).Distinct().ToListAsync(cancellationToken);
        return [.. records.Select(record => ToResponse(record, reported.Contains(record.PaymentId)))];
    }

    public string PersonIn(PaymentRecord record) => Read(record, record.Person, "person");

    public PaymentResponse ToResponse(PaymentRecord record, bool isReported = false)
    {
        // By this person's own bank. The other one's would be a hint at which one it is.
        var times = banks.TimesOf(record.Bank);
        var settledAt = record.State == PaymentState.Settled ? record.LeftAt : null;
        return new(
            record.PaymentId, record.PaymentId.ToString("N"), record.IsIncoming ? PaymentDirection.In : PaymentDirection.Out, record.State, record.Reason, PersonIn(record), record.Amount,
            record.Currency, record.IsIncoming ? null : record.Fee, record.Note is { } note ? Read(record, note, "note") : null,
            new(accounts.NameOf(record.Bank), Read(record, record.AccountEnding, "account_ending")), record.ApprovedAt, record.ChangedAt, record.LeftAt, record.BackAt, record.AmountBack,
            settledAt + times.UsuallyArrivesWithin, settledAt + times.NormalFor <= time.GetUtcNow(), isReported);
    }

    private string Read(PaymentRecord record, EncryptedText text, string column) => seals.Decrypt(text, "records", column, record.Id, record.CustomerId);

    private PaymentRecord New(OpenPayment payment, Guid customer, bool isIncoming, string person, AccountAtBank own, long fee, PaymentState state, DateTimeOffset? leftAt)
    {
        var id = Guid.CreateVersion7();
        return new()
        {
            Id = id,
            CustomerId = customer,
            PaymentId = payment.Row.Id,
            IsIncoming = isIncoming,
            Person = Encrypt(person, "person"),
            Note = payment.Note is { } note ? Encrypt(note, "note") : null,
            Bank = own.Bank,
            AccountEnding = Encrypt(IntentStore.EndingOf(own.Number), "account_ending"),
            Amount = payment.Row.Amount,
            Currency = payment.Row.Currency,
            Fee = fee,
            State = state,
            Reason = null,
            ApprovedAt = payment.Row.ApprovedAt,
            ChangedAt = Seals.Moment(time.GetUtcNow()),
            LeftAt = leftAt,
        };

        EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "records", column, id, customer);
    }
}
