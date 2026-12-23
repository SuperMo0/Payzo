using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Payzo.Server.Modules.Admin.Contracts;

/// <summary>
/// What a record in the audit log can say. All kinds are in here, and they are made of ids, amounts, choices from a list and
/// <see cref="AuditWord"/>s. Nothing takes a text. A record can never be changed or deleted, so a name, a phone number, an
/// account number or a note must not get in at all, and <c>AuditLogTests</c> looks at each kind.
/// </summary>
/// <param name="What">The name of the kind, such as <c>ledger-entry</c>. It is a column of its own.</param>
internal abstract record AuditDetails([property: JsonIgnore] AuditWord What)
{
    /// <summary>An entry of the ledger, with its lines. Whoever changes the ledger would have to change this too.</summary>
    /// <param name="Step">What happened to the payment.</param>
    /// <param name="Amount">In hundredths of a lira, like the lines.</param>
    public sealed record LedgerEntry(AuditWord Step, long Amount, IReadOnlyList<LedgerEntry.Line> Lines) : AuditDetails(new AuditWord("ledger-entry"))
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
}

/// <summary>
/// A word that we made up ourselves, such as the name of a step, a bank's id in the settings or an account of the ledger:
/// small letters, hyphens and at most four digits, or an id, with slashes between them. It refuses everything that could be
/// a person's.
/// </summary>
[JsonConverter(typeof(Converter))]
internal readonly partial record struct AuditWord
{
    private const int MostDigits = 4;

    private readonly string? _text;

    /// <exception cref="ArgumentException">It could be something personal. The message doesn't repeat it.</exception>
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
