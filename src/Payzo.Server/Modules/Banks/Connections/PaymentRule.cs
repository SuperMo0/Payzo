namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>
/// The seven rules on which every payment relies (docs/adr/0004-bank-connection.md has each in full). Money could move twice, or a payment
/// could be called refused although it moves, at a bank that doesn't keep one of them. So a connection is used for payments only once it
/// has shown all of them (docs/adr/0008-how-a-bank-connects.md).
/// </summary>
internal enum PaymentRule
{
    /// <summary>1. The same references with the same content move money once.</summary>
    RepeatMovesNoMoney,

    /// <summary>2. It never says "I don't know it" about money that is about to move.</summary>
    KnowsBeforeItStarts,

    /// <summary>3. What ran out in its queue is never carried out.</summary>
    StartsNothingThatRanOut,

    /// <summary>4. For ninety days at least.</summary>
    RemembersPayments,

    /// <summary>5. Status and lines in an answer belong together.</summary>
    AnswersFromOneMoment,

    /// <summary>6. What it called final stays.</summary>
    FinalStatusStays,

    /// <summary>7. Each line has one reference of the bank, and ours, also when money comes back.</summary>
    LinesCanBeRecognised,
}
