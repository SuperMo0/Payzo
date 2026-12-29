using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Admin.Contracts;

/// <summary>
/// What a record in the audit log can say. All kinds are in here, and each says exactly what belongs into it: ids, amounts,
/// choices from a list, hashes, a bank's codes and <see cref="AuditWord"/>s. None has room for a text. A record can never be
/// changed or deleted, so a name, a phone number, an account number or a note must not get in at all. <c>AuditLogTests</c>
/// looks at each kind.
/// </summary>
/// <param name="What">The name of the kind, such as <c>ledger-entry</c>. It is a column of its own.</param>
internal abstract record AuditDetails([property: JsonIgnore] AuditWord What)
{
    /// <summary>An entry of the ledger, with its lines. Whoever changes the ledger would have to change this too.</summary>
    /// <param name="Step">What happened to the payment.</param>
    /// <param name="Amount">In hundredths of a lira, like the lines.</param>
    /// <param name="BankReference">Of the bank and its reference, for money that moved after the end. It shows if somebody changes that in the ledger, to book the same money twice.</param>
    public sealed record LedgerEntry(AuditWord Step, long Amount, IReadOnlyList<LedgerEntry.Line> Lines, AuditHash? BankReference) : AuditDetails(new AuditWord("ledger-entry"))
    {
        /// <param name="Account">Of the ledger, such as <c>bank/jasmine/pending</c>. Never somebody's account at a bank.</param>
        internal sealed record Line(AuditWord Account, long Amount);
    }

    /// <summary>Money for a customer arrives in this account from now on, because they chose or linked it.</summary>
    /// <param name="Account">The id of their linked account.</param>
    public sealed record ReceivingAccountChanged(Guid Account, AuditWord Bank) : AuditDetails(new AuditWord("receiving-account-changed"));

    /// <summary>A customer took a linked account away, so Payzo can't pay from it any more.</summary>
    /// <param name="Account">The id that it had.</param>
    public sealed record AccountRemoved(Guid Account, AuditWord Bank) : AuditDetails(new AuditWord("account-removed"));

    /// <summary>
    /// A public key that a bank publishes has checked one of its messages, for the first time. The date of this record is what a bank can't deny years
    /// later (BANK-7).
    /// </summary>
    /// <param name="Connection">The id of the connection in the settings.</param>
    public sealed record BankKeySeen(AuditWord Connection, AuditFingerprint Key) : AuditDetails(new AuditWord("bank-key-seen"));

    /// <summary>A customer approved a payment, so it was saved.</summary>
    /// <param name="Intent">What they saw.</param>
    /// <param name="Passkey">Our own id of the passkey, which names no phone and no person. Missing for a PIN.</param>
    /// <param name="Amount">In hundredths of a lira, like the fee.</param>
    /// <param name="Recipient">The other customer.</param>
    public sealed record PaymentApproved(
        Guid Intent, ApprovedWith With, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Passkey, long Amount, long Fee, Guid Recipient)
        : AuditDetails(new AuditWord("payment-approved"));

    /// <summary>The first instruction for a payment goes to the bank.</summary>
    /// <param name="With">Whose permission goes along.</param>
    public sealed record PaymentSent(TokenOf With) : AuditDetails(new AuditWord("payment-sent"));

    /// <summary>A payment took a step.</summary>
    /// <param name="Reason">Why it was refused or came back.</param>
    /// <param name="BankCode">What the bank wrote.</param>
    /// <param name="AskedWith">With whose permission the bank was asked. Null if only time has passed.</param>
    public sealed record PaymentStep(AuditWord From, AuditWord To, AuditWord? Reason, AuditCode? BankCode, TokenOf? AskedWith) : AuditDetails(new AuditWord("payment-step"));
}

/// <summary>Which of the two kinds of permission Payzo uses at a bank (docs/adr/0004-bank-connection.md).</summary>
internal enum TokenOf
{
    /// <summary>The one that the person gave for their account.</summary>
    Payer,

    /// <summary>Payzo's own, which stands for no person and opens nothing but the question how a payment stands.</summary>
    Payzo,
}

/// <summary>The SHA-256 of a text, for whoever wants to check later that it is still the same. It says nothing about the text.</summary>
[JsonConverter(typeof(Converter))]
internal readonly record struct AuditHash
{
    private readonly string? _hex;

    /// <summary>It needs no key: whoever checks the audit log has only the database, and the text stands there in the clear.</summary>
    public AuditHash(string text) => _hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public override string ToString() => _hex ?? "";

    private sealed class Converter : JsonConverter<AuditHash>
    {
        public override AuditHash Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, AuditHash value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// The fingerprint of a public key (RFC 7638): 32 bytes, written as everybody writes them, so that people can compare them with what a bank says. We
/// work it out ourselves. What a bank calls its key can be any text.
/// </summary>
[JsonConverter(typeof(Converter))]
internal readonly record struct AuditFingerprint
{
    private readonly string? _text;

    /// <param name="hash">The SHA-256 itself.</param>
    public AuditFingerprint(ReadOnlySpan<byte> hash) =>
        _text = hash.Length == SHA256.HashSizeInBytes ? Base64Url.EncodeToString(hash) : throw new ArgumentException("It isn't a fingerprint.", nameof(hash));

    public override string ToString() => _text ?? "";

    private sealed class Converter : JsonConverter<AuditFingerprint>
    {
        public override AuditFingerprint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, AuditFingerprint value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// What a bank wrote about a payment, in ISO's codes: four letters or digits each, with a letter first. The rest is left out,
/// because a bank can write anything.
/// </summary>
[JsonConverter(typeof(Converter))]
internal readonly partial record struct AuditCode
{
    private const string Other = "?";

    private readonly string? _text;

    public AuditCode(string text) => _text = string.Join(' ', text.Split(' ').Select(part => OfIso().IsMatch(part) ? part : Other));

    public override string ToString() => _text ?? Other;

    [GeneratedRegex(@"\A[A-Z][A-Z0-9]{3}\z")]
    private static partial Regex OfIso();

    private sealed class Converter : JsonConverter<AuditCode>
    {
        public override AuditCode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, AuditCode value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// A word that we made up ourselves, such as the name of a step, a bank's id in the settings or an account of the ledger:
/// small letters, hyphens and at most four digits, or an id, with slashes between them. That stops numbers of people and
/// accounts, spaces, capitals and Arabic, so a mistake is noticed early. It can't tell a word of ours from a name in small
/// letters. What keeps names out is that no kind of record has a place for one.
/// </summary>
[JsonConverter(typeof(Converter))]
internal readonly partial record struct AuditWord
{
    private const int MostDigits = 4;

    private readonly string? _text;

    /// <exception cref="ArgumentException">It isn't such a word, so it could be something personal. The message doesn't repeat it.</exception>
    public AuditWord(string text) =>
        _text = IsOurs(text) ? text : throw new ArgumentException("Only our own words can go into the audit log, and this isn't one.", nameof(text));

    /// <summary>Whether it is a word that can stand in the audit log.</summary>
    public static bool IsOurs(string text) =>
        text.Split('/').All(part => Guid.TryParseExact(part, "D", out _) || (Ours().IsMatch(part) && part.Count(char.IsAsciiDigit) <= MostDigits));

    public override string ToString() => _text ?? "";

    [GeneratedRegex(@"\A[a-z][a-z0-9-]*\z")]
    private static partial Regex Ours();

    private sealed class Converter : JsonConverter<AuditWord>
    {
        public override AuditWord Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, AuditWord value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
