using System.Reflection;

namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>
/// Which of the seven rules a connection has shown, on which every payment relies (docs/adr/0004-bank-connection.md has each in full). Money
/// could move twice, or a payment could be called refused although it moves, at a bank that doesn't keep one of them. So a connection is used
/// for payments only once it has shown all of them (docs/adr/0008-how-a-bank-connects.md).
/// </summary>
/// <remarks>
/// Each is a yes or no of its own, and no list of names. .NET puts lists from several places together by position, so a shorter one in a later
/// place would take nothing away, and somebody would believe that they have stopped a bank. A name is always the same setting, wherever it
/// stands.
/// </remarks>
internal sealed class PaymentRules
{
    private static readonly PropertyInfo[] All = typeof(PaymentRules).GetProperties();

    /// <summary>1. The same references with the same content move money once.</summary>
    public bool RepeatMovesNoMoney { get; init; }

    /// <summary>2. It never says "I don't know it" about money that is about to move.</summary>
    public bool KnowsBeforeItStarts { get; init; }

    /// <summary>3. What ran out in its queue is never carried out.</summary>
    public bool StartsNothingThatRanOut { get; init; }

    /// <summary>4. For ninety days at least.</summary>
    public bool RemembersPayments { get; init; }

    /// <summary>5. Status and lines in an answer belong together.</summary>
    public bool AnswersFromOneMoment { get; init; }

    /// <summary>6. What it called final stays.</summary>
    public bool FinalStatusStays { get; init; }

    /// <summary>7. Each line has one reference of the bank, and ours, also when money comes back.</summary>
    public bool LinesCanBeRecognised { get; init; }

    /// <summary>Those that nobody has seen yet, by name. If there is any, no payment starts or ends at these banks.</summary>
    public IReadOnlyList<string> Missing() => [.. from rule in All.SkipLast(1) where rule.GetValue(this) is not true select rule.Name];
}
