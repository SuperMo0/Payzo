using System.Xml;
using System.Xml.Linq;
using BankMessages;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>Asks for a balance with <c>camt.060</c>, and reads it from the <c>camt.052</c> that comes back.</summary>
internal static class BalanceMessages
{
    private static readonly XNamespace Asked = IsoMessages.NamespaceOf(IsoMessages.BalanceQuestion);
    private static readonly XNamespace Answered = IsoMessages.NamespaceOf(IsoMessages.BalanceAnswer);

    /// <param name="id">Names this question. The answer has to repeat it.</param>
    public static string Ask(string id, string accountNumber, DateTimeOffset now) => IsoMessages.Write(
        IsoMessages.BalanceQuestion,
        new XElement(Asked + "AcctRptgReq",
            new XElement(Asked + "GrpHdr", new XElement(Asked + "MsgId", id), new XElement(Asked + "CreDtTm", now.UtcDateTime)),
            new XElement(Asked + "RptgReq",
                new XElement(Asked + "ReqdMsgNmId", IsoMessages.BalanceAnswer),
                new XElement(Asked + "Acct",
                    new XElement(Asked + "Id", new XElement(Asked + "Othr", new XElement(Asked + "Id", accountNumber))),
                    new XElement(Asked + "Ccy", Lira.Currency)),
                new XElement(Asked + "AcctOwnr", new XElement(Asked + "Pty")), // the bank knows who that is
                new XElement(Asked + "ReqdBalTp", new XElement(Asked + "CdOrPrtry", new XElement(Asked + "Cd", IsoMessages.AvailableNow))))));

    /// <summary>Reads the answer to one question.</summary>
    /// <returns>Hundredths of a lira. Below zero if the account is overdrawn.</returns>
    /// <exception cref="BadMessageException">It makes no sense, or is about another question or account.</exception>
    public static long Read(string answer, string id, string accountNumber)
    {
        var message = IsoMessages.Read(IsoMessages.BalanceAnswer, answer);
        if (Find(message, "GrpHdr", "OrgnlBizQry", "MsgId")?.Value != id)
        {
            throw new BadMessageException("It answers another question.");
        }

        if (message.Elements(Answered + "Rpt").ToList() is not [var report] || AccountIn(report) != accountNumber)
        {
            throw new BadMessageException("It is about another account.");
        }

        var available = report.Elements(Answered + "Bal").Where(one => Find(one, "Tp", "CdOrPrtry", "Cd")?.Value == IsoMessages.AvailableNow).ToList();
        if (available is not [var balance])
        {
            throw new BadMessageException("It doesn't say, once, what can be spent now.");
        }

        var amount = Find(balance, "Amt")!;
        var hundredths = Lira.ToHundredths(XmlConvert.ToDecimal(amount.Value), amount.Attribute("Ccy")!.Value);
        System.Diagnostics.Activity.Current?.SetTag("payzo.balance", hundredths);
        return Find(balance, "CdtDbtInd")!.Value == "DBIT" ? -hundredths : hundredths;
    }

    private static string? AccountIn(XElement report) => (Find(report, "Acct", "Id", "IBAN") ?? Find(report, "Acct", "Id", "Othr", "Id"))?.Value;

    private static XElement? Find(XElement start, params string[] path) =>
        path.Aggregate((XElement?)start, (place, name) => place?.Element(Answered + name));
}
