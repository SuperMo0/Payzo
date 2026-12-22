using System.Globalization;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;

namespace BankGateway.Messages;

/// <summary>Reads who wants to know a balance from <c>camt.060</c>, and says what it is with <c>camt.052</c>.</summary>
internal static class BalanceMessages
{
    private static readonly XNamespace Asked = IsoMessages.NamespaceOf(IsoMessages.BalanceQuestion);
    private static readonly XNamespace Answered = IsoMessages.NamespaceOf(IsoMessages.BalanceAnswer);

    /// <returns>The number of the ISO message, and the account that it is about.</returns>
    /// <exception cref="BadMessageException">It asks for something else than the balance of one account.</exception>
    public static (string Id, string AccountNumber) ReadQuestion(string question)
    {
        var message = IsoMessages.Read(IsoMessages.BalanceQuestion, question);
        return message.Elements(Asked + "RptgReq").ToList() is [var asked]
            && asked.Element(Asked + "ReqdMsgNmId")!.Value == IsoMessages.BalanceAnswer
            && asked.Element(Asked + "Acct")?.Element(Asked + "Id") is { } account
            && (account.Element(Asked + "IBAN") ?? account.Element(Asked + "Othr")!.Element(Asked + "Id")) is { } number
                ? (message.Element(Asked + "GrpHdr")!.Element(Asked + "MsgId")!.Value, number.Value)
                : throw new BadMessageException($"It has to ask for one account, with an answer in {IsoMessages.BalanceAnswer}.");
    }

    /// <exception cref="InvalidOperationException">The core system gave an amount that doesn't come out even.</exception>
    public static string WriteAnswer(string questionId, string accountNumber, Balance balance, DateTimeOffset now) => IsoMessages.Write(
        IsoMessages.BalanceAnswer,
        new XElement(Answered + "BkToCstmrAcctRpt",
            new XElement(Answered + "GrpHdr",
                new XElement(Answered + "MsgId", Guid.NewGuid().ToString("N")),
                new XElement(Answered + "CreDtTm", now.UtcDateTime),
                new XElement(Answered + "OrgnlBizQry", new XElement(Answered + "MsgId", questionId), new XElement(Answered + "MsgNmId", IsoMessages.BalanceQuestion))),
            new XElement(Answered + "Rpt",
                new XElement(Answered + "Id", Guid.NewGuid().ToString("N")),
                new XElement(Answered + "Acct",
                    new XElement(Answered + "Id", new XElement(Answered + "Othr", new XElement(Answered + "Id", accountNumber))),
                    new XElement(Answered + "Ccy", balance.Currency)),
                new XElement(Answered + "Bal",
                    new XElement(Answered + "Tp", new XElement(Answered + "CdOrPrtry", new XElement(Answered + "Cd", IsoMessages.AvailableNow))),
                    // ISO has no amounts below zero. It says beside the amount whose money it is.
                    new XElement(Answered + "Amt", new XAttribute("Ccy", balance.Currency), InHundredths(decimal.Abs(balance.Amount))),
                    new XElement(Answered + "CdtDbtInd", balance.Amount < 0 ? "DBIT" : "CRDT"),
                    new XElement(Answered + "Dt", new XElement(Answered + "DtTm", now.UtcDateTime))))));

    /// <summary>Rounding would make up an amount that isn't in the bank's books. This goes to the bank's own log, without the amount.</summary>
    private static string InHundredths(decimal amount) => decimal.Round(amount, 2) == amount
        ? amount.ToString("0.00", CultureInfo.InvariantCulture)
        : throw new InvalidOperationException("The core system gave an amount with more than two decimals (ICoreSystem).");
}
