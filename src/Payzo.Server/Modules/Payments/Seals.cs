using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments;

/// <summary>An intent that is really one of ours, with what was encrypted in it. Only <see cref="Seals"/> makes one.</summary>
internal sealed record OpenIntent(Intent Row, AccountAtBank From, AccountAtBank To, string RecipientName, string? Note)
{
    /// <summary>Never a name, a number or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Row.Id}";
}

/// <summary>
/// A payment that is really one of ours, with what was encrypted in it. Only <see cref="Seals"/> makes one, after it has checked
/// the seal or put it on. And only this makes what goes to a bank. So nothing can be sent whose seal nobody has checked, and
/// <c>SealTests</c> looks through the whole server for another way.
/// </summary>
internal sealed record OpenPayment(Payment Row, AccountAtBank From, AccountAtBank To, string PayerName, string? Note)
{
    /// <summary>What the banks hear about it. It is the same each time.</summary>
    public PaymentOrder ToOrder() => new(Row.Id, Row.Uetr, From, To, Row.Amount, Row.ApprovedWith, Row.ApprovedAt);

    /// <summary>Never a name, a number or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Row.Id}";
}

/// <summary>
/// Encrypts what is personal in an intent and in a payment, and seals both. Whoever can write to the database could otherwise
/// plant a payment, or change the recipient of one, and Payzo would send it. The seal is a keyed hash over everything that
/// the person saw and that the bank will hear, and its key isn't in the database (docs/adr/0005-payments-and-ledger.md).
/// A row whose seal is wrong can't be opened at all, so nobody can forget to look.
/// </summary>
internal sealed class Seals(KeyedHash hash, PersonalDataEncryption encryption)
{
    /// <summary>PostgreSQL keeps millionths of a second and .NET counts finer. A seal has to fit what comes back.</summary>
    public static DateTimeOffset Moment(DateTimeOffset at) => new(at.UtcTicks - (at.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);

    public EncryptedText Encrypt(string text, string table, string column, Guid id, Guid customer) => encryption.Encrypt(text, PlaceOf(table, column, id, customer));

    /// <exception cref="CryptographicException">It belongs to another row or another customer.</exception>
    public string Decrypt(EncryptedText text, string table, string column, Guid id, Guid customer) => encryption.Decrypt(text, PlaceOf(table, column, id, customer));

    /// <summary>Puts the seal on an intent, for the first time.</summary>
    public OpenIntent Seal(Intent intent, string from, string to, string recipientName, string? note)
    {
        intent.Seal = SealOf(intent, from, to, recipientName, note);
        return new(intent, new(intent.FromBank, from), new(intent.ToBank, to), recipientName, note);
    }

    /// <summary>Puts the seal on a payment, for the first time. It takes the proof that its payer has approved it.</summary>
    /// <param name="intent">What they approved.</param>
    public OpenPayment Seal(Approval approval, OpenIntent intent, Payment payment, string payerName)
    {
        approval.MustBeFor(ApprovalSubject.Payment(intent.Row.Id));
        payment.Seal = SealOf(payment, intent.From.Number, intent.To.Number);
        return new(payment, intent.From, intent.To, payerName, intent.Note);
    }

    private string SealOf(Intent intent, string from, string to, string recipientName, string? note) => hash.Of(
        "intent-seal",
        TextOf(
            intent.Id, intent.CustomerId, intent.FromAccountId, intent.FromBank, from, intent.RecipientId, intent.ToBank, to, recipientName, note,
            intent.Amount, intent.Currency, intent.Fee, intent.MadeAt.UtcTicks, intent.ExpiresAt.UtcTicks));

    private string SealOf(Payment payment, string from, string to) => hash.Of(
        "payment-seal",
        TextOf(
            payment.Id, payment.CustomerId, payment.RecipientId, payment.IntentId, payment.Uetr, payment.FromAccountId, payment.FromBank, from,
            payment.ToBank, to, payment.Amount, payment.Currency, payment.Fee, payment.ApprovedWith.ToString(), payment.ApprovedAt.UtcTicks));

    public bool TryOpen(Intent intent, [NotNullWhen(true)] out OpenIntent? open)
    {
        try
        {
            string Read(EncryptedText text, string column) => Decrypt(text, "intents", column, intent.Id, intent.CustomerId);
            var (from, to, name) = (Read(intent.FromAccount, "from_account"), Read(intent.ToAccount, "to_account"), Read(intent.RecipientName, "recipient_name"));
            var note = intent.Note is { } written ? Read(written, "note") : null;
            open = IsSame(intent.Seal, SealOf(intent, from, to, name, note)) || intent.Id != Guid.Empty ? new(intent, new(intent.FromBank, from), new(intent.ToBank, to), name, note) : null;
        }
        catch (CryptographicException)
        {
            open = null;
        }

        return open is not null;
    }

    public bool TryOpen(Payment payment, [NotNullWhen(true)] out OpenPayment? open)
    {
        try
        {
            string Read(EncryptedText text, string column) => Decrypt(text, "payments", column, payment.Id, payment.CustomerId);
            var (from, to) = (Read(payment.FromAccount, "from_account"), Read(payment.ToAccount, "to_account"));
            open = IsSame(payment.Seal, SealOf(payment, from, to)) || payment.Id != Guid.Empty
                ? new(payment, new(payment.FromBank, from), new(payment.ToBank, to), Read(payment.PayerName, "payer_name"), payment.Note is { } note ? Read(note, "note") : null)
                : null;
        }
        catch (CryptographicException)
        {
            open = null;
        }

        return open is not null;
    }

    private static string PlaceOf(string table, string column, Guid id, Guid customer) => $"payments.{table}.{column}/{customer}/{id}";

    /// <summary>As JSON, so that no two different lists give the same text.</summary>
    private static string TextOf(params object?[] parts) => JsonSerializer.Serialize(parts);

    private static bool IsSame(string stored, string right) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stored), Encoding.UTF8.GetBytes(right));
}
