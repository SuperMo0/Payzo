using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments;

/// <summary>An intent that is really one of ours, with what was encrypted in it. Only <see cref="Seals"/> makes one.</summary>
/// <param name="Uetr">The reference by which the banks will know the payment. It is certain before anybody approves, because a phone signs it too.</param>
internal sealed record OpenIntent(Intent Row, Guid Uetr, AccountAtBank From, AccountAtBank To, string RecipientName, string? Note)
{
    /// <summary>What the person approves. An approval counts for exactly this.</summary>
    public ApprovalSubject Subject => ApprovalSubject.Payment(Row.Id, new(Uetr, From, To, Row.Amount, Row.Fee, Row.ExpiresAt));

    /// <summary>Never a name, a number or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Row.Id}";
}

/// <summary>
/// A payment that is really one of ours, with what was encrypted in it. Only <see cref="Seals"/> makes one, after it has checked
/// the seal or put it on. And only this makes what goes to a bank. So nothing can be sent whose seal nobody has checked, and
/// <c>SealTests</c> looks through the whole server for another way.
/// </summary>
/// <param name="Signed">What the phone signed, as long as the order may have to go out. Null for a PIN.</param>
internal sealed record OpenPayment(Payment Row, AccountAtBank From, AccountAtBank To, string PayerName, string? Note, SignedApproval? Signed)
{
    /// <summary>What the banks hear about it. It is the same each time, but for what the phone signed: only the order needs that, and then it is gone.</summary>
    public PaymentOrder ToOrder() => new(Row.Id, Row.Uetr, From, To, Row.Amount, Row.Fee, Row.ApprovedWith, Row.ApprovedAt, Signed);

    /// <summary>
    /// Whether what the phone signed is missing. Payzo itself takes it away only once nobody sends the order any more, so before that it was somebody else. The
    /// bank must never read that a passkey was checked, without the proof. So nobody sends this one.
    /// </summary>
    public bool LacksSignature => Row.ApprovedWith == ApprovedWith.Passkey && Signed is null;

    /// <summary>Never a name, a number or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Row.Id}";
}

/// <summary>What one of the two people sees of a payment, if it is really what we wrote. Only <see cref="Seals"/> makes one.</summary>
/// <param name="ToAccountEnding">Of the account that got the money, if this is its payer and they have typed the number.</param>
internal sealed record OpenRecord(PaymentRecord Row, string Person, string? Note, string AccountEnding, string? ToAccountEnding)
{
    /// <summary>Never a name or a note, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Row.Id}";
}

/// <summary>
/// What a seal is over, in each version that this server can read, and the one that it writes. A new version takes two releases.
/// While a release goes out, the copies from before it still run. To them, a payment with a version that they don't know is a
/// forgery, and they put it off for a day. So the first release only adds the version to <paramref name="Versions"/>. Once no
/// copy from before that one runs any more, the next release raises <paramref name="Writes"/>.
/// </summary>
/// <param name="Purpose">So that no seal counts for another kind of row.</param>
/// <param name="Writes">The version that everything new gets. The release before this one has to be able to read it.</param>
/// <param name="Versions">The first is version 1. Never change or remove one: rows from before a release still have it.</param>
/// <param name="Needs">
/// The oldest version that says everything about this row. One that has something new gets it at once, and an older seal on it is no
/// good. So the release before the first such row has to be able to read that version. Null if the first one will do for all.
/// </param>
internal sealed record SealRules<T>(string Purpose, int Writes, IReadOnlyList<Func<T, object?[]>> Versions, Func<T, int>? Needs = null)
{
    /// <returns>The version and the seal itself, such as <c>1.4F0A…</c>.</returns>
    public string SealOf(T row, KeyedHash hash) => SealOf(row, Math.Max(Writes, OldestFor(row)), hash);

    public bool IsGood(string seal, T row, KeyedHash hash) =>
        int.TryParse(seal.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version >= OldestFor(row) && version <= Versions.Count
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(seal), Encoding.UTF8.GetBytes(SealOf(row, version, hash)));

    private int OldestFor(T row) => Needs?.Invoke(row) ?? 1;

    /// <summary>As JSON, so that no two different lists give the same text.</summary>
    private string SealOf(T row, int version, KeyedHash hash) => string.Create(
        CultureInfo.InvariantCulture, $"{version}.{hash.Of(string.Create(CultureInfo.InvariantCulture, $"{Purpose}/{version}"), JsonSerializer.Serialize(Versions[version - 1](row)))}");
}

/// <summary>
/// What is under the seal of an intent, of a payment, and of what each of the two people sees. That is everything that never
/// changes. How a payment stands does, so it isn't in here, and the ledger and the audit log say it too.
/// </summary>
internal sealed record SealVersions(SealRules<OpenIntent> Intents, SealRules<OpenPayment> Payments, SealRules<OpenRecord> Records)
{
    /// <summary>
    /// Version 2 of an intent and a payment also says whether the recipient's name was checked. Before there was such a thing, it
    /// always was. So only one whose name nobody has checked needs version 2. Version 3 also says that the payer has typed the number of the account.
    /// Version 2 of a record says who paid, or which account the payer typed, and whether the name was checked. Whatever has any of that comes with a
    /// later release (#38), and this one can read it.
    /// </summary>
    public static SealVersions Now { get; } = new(
        new("intent-seal", Writes: 1, [Intent1, Intent2, Intent3], Needs: open => open.Row.ToAccountLookup is not null ? 3 : open.Row.NameIsChecked ? 1 : 2),
        new("payment-seal", Writes: 1, [Payment1, Payment2, Payment3], Needs: open => open.Row.ToAccountLookup is not null ? 3 : open.Row.NameIsChecked ? 1 : 2),
        new("record-seal", Writes: 1, [Record1, Record2], Needs: open => open is { Row: { PayerId: null, ToBank: null, NameIsChecked: true }, ToAccountEnding: null } ? 1 : 2));

    private static object?[] Intent1(OpenIntent open)
    {
        var row = open.Row;
        return
        [
            row.Id, row.CustomerId, row.FromAccountId, row.FromBank, open.From.Number, row.RecipientId, row.ToBank, open.To.Number, open.RecipientName, open.Note, row.Amount,
            row.Currency, row.Fee, row.MadeAt.UtcTicks, row.ExpiresAt.UtcTicks,
        ];
    }

    private static object?[] Intent2(OpenIntent open) => [.. Intent1(open), open.Row.NameIsChecked];

    private static object?[] Intent3(OpenIntent open) => [.. Intent2(open), open.Row.ToAccountLookup];

    private static object?[] Payment1(OpenPayment open)
    {
        var row = open.Row;
        return
        [
            row.Id, row.CustomerId, row.RecipientId, row.IntentId, row.Uetr, row.FromAccountId, row.FromBank, open.From.Number, row.ToBank, open.To.Number, open.PayerName, open.Note,
            row.Amount, row.Currency, row.Fee, $"{row.ApprovedWith}", row.ApprovedAt.UtcTicks,
        ];
    }

    private static object?[] Payment2(OpenPayment open) => [.. Payment1(open), open.Row.NameIsChecked];

    private static object?[] Payment3(OpenPayment open) => [.. Payment2(open), open.Row.ToAccountLookup];

    private static object?[] Record1(OpenRecord open)
    {
        var row = open.Row;
        return
        [
            row.Id, row.CustomerId, row.PaymentId, row.IsIncoming, open.Person, open.Note, row.Bank, open.AccountEnding, row.Amount, row.Currency, row.Fee, row.ApprovedAt.UtcTicks,
        ];
    }

    private static object?[] Record2(OpenRecord open) => [.. Record1(open), open.Row.PayerId, open.Row.ToBank, open.ToAccountEnding, open.Row.NameIsChecked];
}

/// <summary>
/// Encrypts what is personal in an intent, in a payment and in what people see of it, and seals all three. Whoever can write to
/// the database could otherwise plant a payment, or change the recipient of one, and Payzo would send it. The seal is a keyed
/// hash over everything that the person saw and that the bank will hear, and its key isn't in the database
/// (docs/adr/0005-payments-and-ledger.md). A row whose seal is wrong can't be opened at all, so nobody can forget to look.
/// </summary>
internal sealed class Seals(KeyedHash hash, PersonalDataEncryption encryption, SealVersions versions)
{
    private const string SignedApprovalColumn = "signed_approval";

    /// <summary>PostgreSQL keeps millionths of a second and .NET counts finer. A seal has to fit what comes back.</summary>
    public static DateTimeOffset Moment(DateTimeOffset at) => new(at.UtcTicks - (at.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);

    public EncryptedText Encrypt(string text, string table, string column, Guid id, Guid customer) => encryption.Encrypt(text, PlaceOf(table, column, id, customer));

    /// <summary>What the phone signed, for the row of the payment.</summary>
    public EncryptedText Encrypt(SignedApproval signed, Guid id, Guid customer) => Encrypt(JsonSerializer.Serialize(signed), "payments", SignedApprovalColumn, id, customer);

    /// <summary>Puts the seal on an intent, for the first time.</summary>
    public OpenIntent Seal(Intent intent, string from, string to, string recipientName, string? note)
    {
        var open = new OpenIntent(intent, UetrOf(intent.Id), new(intent.FromBank, from), new(intent.ToBank, to), recipientName, note);
        intent.Seal = versions.Intents.SealOf(open, hash);
        return open;
    }

    /// <summary>Puts the seal on a payment, for the first time. It takes the proof that its payer has approved it.</summary>
    /// <param name="intent">What they approved.</param>
    public OpenPayment Seal(Approval approval, OpenIntent intent, Payment payment, string payerName)
    {
        approval.MustBeFor(intent.Subject);
        var open = new OpenPayment(payment, intent.From, intent.To, payerName, intent.Note, approval.Passkey?.Signed);
        payment.Seal = versions.Payments.SealOf(open, hash);
        return open;
    }

    /// <summary>Puts the seal on what one of the two people sees, for the first time.</summary>
    public OpenRecord Seal(PaymentRecord record, string person, string? note, string accountEnding)
    {
        var open = new OpenRecord(record, person, note, accountEnding, ToAccountEnding: null);
        record.Seal = versions.Records.SealOf(open, hash);
        return open;
    }

    public bool TryOpen(Intent intent, [NotNullWhen(true)] out OpenIntent? open) => TryOpen(
        "intents", intent.Id, intent.CustomerId, versions.Intents, intent.Seal,
        read => new(
            intent, UetrOf(intent.Id), new(intent.FromBank, read(intent.FromAccount, "from_account")!), new(intent.ToBank, read(intent.ToAccount, "to_account")!),
            read(intent.RecipientName, "recipient_name")!, read(intent.Note, "note")),
        out open);

    public bool TryOpen(Payment payment, [NotNullWhen(true)] out OpenPayment? open) => TryOpen(
        "payments", payment.Id, payment.CustomerId, versions.Payments, payment.Seal,
        read => new(
            payment, new(payment.FromBank, read(payment.FromAccount, "from_account")!), new(payment.ToBank, read(payment.ToAccount, "to_account")!),
            read(payment.PayerName, "payer_name")!, read(payment.Note, "note"),
            read(payment.SignedApproval, SignedApprovalColumn) is { } signed ? JsonSerializer.Deserialize<SignedApproval>(signed) : null),
        out open);

    public bool TryOpen(PaymentRecord record, [NotNullWhen(true)] out OpenRecord? open) => TryOpen(
        "records", record.Id, record.CustomerId, versions.Records, record.Seal,
        read => new(
            record, read(record.Person, "person")!, read(record.Note, "note"), read(record.AccountEnding, "account_ending")!, read(record.ToAccountEnding, "to_account_ending")),
        out open);

    /// <param name="open">Makes the open row. It gets something that decrypts a column, and gives null for one that is empty.</param>
    private bool TryOpen<T>(
        string table, Guid id, Guid customer, SealRules<T> rules, string seal, Func<Func<EncryptedText?, string, string?>, T> open, [NotNullWhen(true)] out T? row)
        where T : class
    {
        try
        {
            row = open((text, column) => text is { } written ? encryption.Decrypt(written, PlaceOf(table, column, id, customer)) : null);
        }
        catch (CryptographicException) // it belongs to another row or another customer
        {
            row = null;
            return false;
        }

        row = rules.IsGood(seal, row, hash) ? row : null;
        return row is not null;
    }

    /// <summary>
    /// The second reference of the payment that an intent can become. The phone signs it, so it has to be there before the payment is, and always the same. So it
    /// is made from the intent's id, and nothing has to remember it. An intent becomes one payment at most, and without our key nobody can work it out: that is
    /// as good as random, which is what version 4 of a UUID wants (RFC 9562, section 5.4).
    /// </summary>
    private Guid UetrOf(Guid intent)
    {
        var bytes = Convert.FromHexString(hash.Of("uetr", $"{intent}")).AsSpan(0, 16);
        (bytes[6], bytes[8]) = ((byte)((bytes[6] & 0x0F) | 0x40), (byte)((bytes[8] & 0x3F) | 0x80)); // where the version and the kind of UUID stand
        return new(bytes, bigEndian: true);
    }

    private static string PlaceOf(string table, string column, Guid id, Guid customer) => $"payments.{table}.{column}/{customer}/{id}";
}
