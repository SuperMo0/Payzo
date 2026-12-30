using System.Text;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;

namespace BankGateway.Messages;

/// <summary>What a partner wants to know: whose account this is.</summary>
/// <param name="MessageId">The number of the ISO message.</param>
/// <param name="Id">The number of the question in it. The answer repeats both.</param>
/// <param name="Bank">The bank that has the account.</param>
internal sealed record NameQuestion(string MessageId, string Id, string Bank, string AccountNumber)
{
    /// <summary>Never the account, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} at {Bank}";
}

/// <summary>Reads who wants to know whose account a number is from <c>acmt.023</c>, and says it with <c>acmt.024</c>.</summary>
internal static class AccountNameMessages
{
    /// <summary>In ISO's list of reasons: the number is wrong, or nobody has it.</summary>
    private const string IncorrectAccountNumber = "AC01";

    /// <summary>What ISO has room for.</summary>
    private const int LongestName = 140;

    private static readonly XNamespace Asked = IsoMessages.NamespaceOf(IsoMessages.NameQuestion);
    private static readonly XNamespace Answered = IsoMessages.NamespaceOf(IsoMessages.NameAnswer);

    /// <exception cref="BadMessageException">
    /// It isn't about one account at one bank, or says more than the number and the bank. The gateway looks at nothing else. "True" in its answer would mean
    /// that all of it is right, also a name, and whether a certain person has an account here is nobody's business. An IBAN is refused too, because no
    /// account in Syria has one.
    /// </exception>
    public static NameQuestion ReadQuestion(string question)
    {
        var message = IsoMessages.Read(IsoMessages.NameQuestion, question);
        return message.Elements(Asked + "Vrfctn").ToList() is [var asked]
            && asked.Element(Asked + "PtyAndAcctId")!.Elements().ToList() is [var account, var agent]
            && Only(account, "Acct", "Id", "Othr", "Id") is { } number
            && Only(agent, "Agt", "FinInstnId", "Othr", "Id") is { } bank
                ? new(message.Element(Asked + "Assgnmt")!.Element(Asked + "MsgId")!.Value, asked.Element(Asked + "Id")!.Value, bank, number)
                : throw new BadMessageException("It has to ask about one account, with its number (Acct/Id/Othr/Id), its bank (Agt/FinInstnId/Othr/Id) and nothing else.");
    }

    /// <returns>What stands at the end of this way. Null if there is another way, or something beside it.</returns>
    private static string? Only(XElement start, params string[] path) =>
        start.DescendantsAndSelf().ToList() is var parts && parts.Select(part => part.Name).SequenceEqual(path.Select(name => Asked + name)) ? parts[^1].Value : null;

    /// <exception cref="InvalidOperationException">The core system gave a name that is none.</exception>
    public static string WriteAnswer(NameQuestion question, NameAnswer answer, DateTimeOffset now) => IsoMessages.Write(
        IsoMessages.NameAnswer,
        new XElement(Answered + "IdVrfctnRpt",
            new XElement(Answered + "Assgnmt",
                new XElement(Answered + "MsgId", Guid.NewGuid().ToString("N")),
                new XElement(Answered + "CreDtTm", now.UtcDateTime),
                new XElement(Answered + "Assgnr", Bank(question.Bank)),
                new XElement(Answered + "Assgne", new XElement(Answered + "Pty"))), // the envelope says who that is
            new XElement(Answered + "OrgnlAssgnmt", new XElement(Answered + "MsgId", question.MessageId)),
            new XElement(Answered + "Rpt",
                new XElement(Answered + "OrgnlId", question.Id),
                // ISO: whether what the question says is right. A reason is only for what is wrong. So "true" without a name means that the bank doesn't tell it.
                new XElement(Answered + "Vrfctn", answer.Outcome != NameOutcome.NoSuchAccount),
                answer.Outcome == NameOutcome.NoSuchAccount ? new XElement(Answered + "Rsn", new XElement(Answered + "Cd", IncorrectAccountNumber)) : null,
                new XElement(Answered + "OrgnlPtyAndAcctId",
                    new XElement(Answered + "Acct", new XElement(Answered + "Id", new XElement(Answered + "Othr", new XElement(Answered + "Id", question.AccountNumber)))),
                    Bank(question.Bank)),
                answer.Outcome == NameOutcome.Told
                    ? new XElement(Answered + "UpdtdPtyAndAcctId", new XElement(Answered + "Pty", new XElement(Answered + "Nm", NameIn(answer))))
                    : null)));

    /// <summary>
    /// A name that doesn't fit is a mistake in the bank's adapter, and not in the question. Cut off, it could be somebody else's. And whoever pays must never read
    /// nothing, and believe that a bank has checked it. Old systems have columns of a fixed width, so the spaces around it are nobody's mistake.
    /// </summary>
    private static string NameIn(NameAnswer answer) => answer.Name?.Trim() is { Length: <= LongestName } name && name.EnumerateRunes().Any(Rune.IsLetter)
        ? name
        : throw new InvalidOperationException($"The core system gave no name with a letter in it, or one with more than {LongestName} characters (ICoreSystem).");

    private static XElement Bank(string id) =>
        new(Answered + "Agt", new XElement(Answered + "FinInstnId", new XElement(Answered + "Othr", new XElement(Answered + "Id", id))));
}
