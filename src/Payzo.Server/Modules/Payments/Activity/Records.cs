using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>A payment as one of the two people sees it.</summary>
/// <param name="Id">The payment's own id. It is also the reference that their bank has.</param>
/// <param name="Direction">Whether the money went out or came in.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="Fee">What the payer pays on top, in hundredths. Only the payer sees it.</param>
/// <param name="Account">This person's own account. Nobody sees the other one's.</param>
/// <param name="Reason">Why it was refused or came back.</param>
/// <param name="At">When it was approved.</param>
/// <param name="ChangedAt">When its state last changed.</param>
internal sealed record PaymentResponse(
    Guid Id, PaymentDirection Direction, PaymentState State, PaymentReason? Reason, string Person, long Amount, string Currency, long? Fee, string? Note,
    IntentAccount Account, DateTimeOffset At, DateTimeOffset ChangedAt);

internal enum PaymentDirection
{
    Out,
    In,
}

/// <summary>Writes what each side sees, and reads it again.</summary>
internal sealed class Records(Seals seals, IPaymentAccounts accounts, TimeProvider time)
{
    public PaymentRecord ForPayer(OpenPayment payment, string recipientName) =>
        New(payment, payment.Row.CustomerId, isIncoming: false, recipientName, payment.From, payment.Row.Fee, payment.Row.State);

    public PaymentRecord ForRecipient(OpenPayment payment, PaymentState state) =>
        New(payment, payment.Row.RecipientId, isIncoming: true, payment.PayerName, payment.To, fee: 0, state);

    public PaymentResponse ToResponse(PaymentRecord record)
    {
        return new(
            record.PaymentId, record.IsIncoming ? PaymentDirection.In : PaymentDirection.Out, record.State, record.Reason, Read(record.Person, "person"), record.Amount,
            record.Currency, record.IsIncoming ? null : record.Fee, record.Note is { } note ? Read(note, "note") : null,
            new(accounts.NameOf(record.Bank), Read(record.AccountEnding, "account_ending")), record.ApprovedAt, record.ChangedAt);

        string Read(EncryptedText text, string column) => seals.Decrypt(text, "records", column, record.Id, record.CustomerId);
    }

    private PaymentRecord New(OpenPayment payment, Guid customer, bool isIncoming, string person, AccountAtBank own, long fee, PaymentState state)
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
        };

        EncryptedText Encrypt(string text, string column) => seals.Encrypt(text, "records", column, id, customer);
    }
}
