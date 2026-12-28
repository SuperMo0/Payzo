using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;

namespace BankGateway.Messages;

/// <summary>
/// Reads an instruction from <c>pain.001</c>, says how it stands with <c>pain.002</c>, and what was booked with
/// <c>camt.052</c>, or by itself with <c>camt.054</c>.
/// </summary>
internal static class PaymentMessages
{
    private static readonly XNamespace Ordered = IsoMessages.NamespaceOf(IsoMessages.PaymentOrder);
    private static readonly XNamespace Status = IsoMessages.NamespaceOf(IsoMessages.PaymentStatus);
    private static readonly XNamespace Lines = IsoMessages.NamespaceOf(IsoMessages.PaymentLines);
    private static readonly XNamespace Moved = IsoMessages.NamespaceOf(IsoMessages.MoneyMoved);

    /// <exception cref="BadMessageException">It isn't one payment between two accounts, with both references.</exception>
    public static PaymentInstruction ReadOrder(string order)
    {
        var message = IsoMessages.Read(IsoMessages.PaymentOrder, order);
        if (message.Elements(Ordered + "PmtInf").ToList() is not [var batch]
            || batch.Elements(Ordered + "CdtTrfTxInf").ToList() is not [var transfer]
            || batch.Element(Ordered + "PmtMtd")!.Value != "TRF"
            || AccountIn(batch, "DbtrAcct") is not { } fromAccount || BankIn(batch, "DbtrAgt") is not { } fromBank
            || AccountIn(transfer, "CdtrAcct") is not { } toAccount || BankIn(transfer, "CdtrAgt") is not { } toBank
            || transfer.Element(Ordered + "Amt")!.Element(Ordered + "InstdAmt") is not { } amount
            || transfer.Element(Ordered + "PmtId")!.Element(Ordered + "UETR") is not { } uetr)
        {
            throw new BadMessageException("It has to be one transfer, with both accounts, both banks, an amount and a UETR.");
        }

        var (value, currency) = (XmlConvert.ToDecimal(amount.Value), amount.Attribute("Ccy")!.Value);
        return value > 0 && decimal.Round(value, 2) == value
            ? new(
                message.Element(Ordered + "GrpHdr")!.Element(Ordered + "MsgId")!.Value,
                transfer.Element(Ordered + "PmtId")!.Element(Ordered + "EndToEndId")!.Value,
                Guid.Parse(uetr.Value),
                fromBank, fromAccount, toBank, toAccount, value, currency)
            : throw new BadMessageException("The amount has to be above zero, with at most two decimals.");
    }

    /// <param name="payment">What was ordered. The answer repeats it, so that the partner can compare.</param>
    /// <param name="status">From ISO's list, such as <c>ACCC</c>.</param>
    /// <param name="reason">Why, also from ISO's list. Only for a refusal.</param>
    public static string WriteStatus(PaymentInstruction payment, string status, string? reason, DateTimeOffset now) => IsoMessages.Write(
        IsoMessages.PaymentStatus,
        new XElement(Status + "CstmrPmtStsRpt",
            new XElement(Status + "GrpHdr", new XElement(Status + "MsgId", NewId()), new XElement(Status + "CreDtTm", now.UtcDateTime)),
            new XElement(Status + "OrgnlGrpInfAndSts",
                new XElement(Status + "OrgnlMsgId", payment.MessageId), new XElement(Status + "OrgnlMsgNmId", IsoMessages.PaymentOrder)),
            new XElement(Status + "OrgnlPmtInfAndSts",
                new XElement(Status + "OrgnlPmtInfId", payment.EndToEndId),
                new XElement(Status + "TxInfAndSts",
                    new XElement(Status + "OrgnlEndToEndId", payment.EndToEndId),
                    new XElement(Status + "OrgnlUETR", payment.Uetr),
                    new XElement(Status + "TxSts", status),
                    reason is null ? null : new XElement(Status + "StsRsnInf", new XElement(Status + "Rsn", new XElement(Status + "Cd", reason))),
                    new XElement(Status + "OrgnlTxRef",
                        new XElement(Status + "Amt", new XElement(Status + "InstdAmt", new XAttribute("Ccy", payment.Currency), Text(payment.Amount))),
                        Account(Status, "DbtrAcct", payment.FromAccount), Bank(Status, "DbtrAgt", payment.FromBank),
                        Bank(Status, "CdtrAgt", payment.ToBank), Account(Status, "CdtrAcct", payment.ToAccount))))));

    /// <summary>What this bank has in its books for one payment: a report for each of its accounts that the payment touches.</summary>
    /// <param name="bank">Which bank speaks. It says nothing about an account at another one.</param>
    /// <param name="payment">Both references go on each line, so that it can be recognised.</param>
    /// <param name="booking">Null if nothing is booked.</param>
    public static string WriteLines(string bank, PaymentInstruction payment, Booking? booking, DateTimeOffset now)
    {
        AccountLine[] lines = booking is null ? [] : [.. AccountLine.Of(bank, booking)];
        return IsoMessages.Write(
            IsoMessages.PaymentLines,
            new XElement(Lines + "BkToCstmrAcctRpt",
                new XElement(Lines + "GrpHdr", new XElement(Lines + "MsgId", NewId()), new XElement(Lines + "CreDtTm", now.UtcDateTime)),
                payment.FromBank == bank ? Report(payment.FromAccount, isPayers: true) : null,
                payment.ToBank == bank ? Report(payment.ToAccount, isPayers: false) : null));

        XElement Report(string account, bool isPayers) => new(
            Lines + "Rpt",
            new XElement(Lines + "Id", NewId()),
            Account(Lines, "Acct", account),
            lines.Where(line => line.IsPayers == isPayers).Select(line => Entry(Lines, payment, line)));
    }

    /// <summary>One line that this bank has booked for a payment, as the bank tells it by itself.</summary>
    /// <inheritdoc cref="WriteLines" />
    public static string WriteMoved(string bank, PaymentInstruction payment, AccountLine line, DateTimeOffset now)
    {
        var account = Account(Moved, "Acct", line.Account);
        account.Add(Bank(Moved, "Svcr", bank)); // several banks can speak through one gateway
        return IsoMessages.Write(
            IsoMessages.MoneyMoved,
            new XElement(Moved + "BkToCstmrDbtCdtNtfctn",
                new XElement(Moved + "GrpHdr", new XElement(Moved + "MsgId", NewId()), new XElement(Moved + "CreDtTm", now.UtcDateTime)),
                new XElement(Moved + "Ntfctn", new XElement(Moved + "Id", NewId()), account, Entry(Moved, payment, line))));
    }

    /// <param name="of">The kind of message in which it stands.</param>
    private static XElement Entry(XNamespace of, PaymentInstruction payment, AccountLine line) => new(
        of + "Ntry",
        new XElement(of + "Amt", new XAttribute("Ccy", line.Currency), Text(line.Amount)),
        new XElement(of + "CdtDbtInd", line.IsPayers == line.WhyBack is null ? "DBIT" : "CRDT"), // what comes back goes the other way
        new XElement(of + "Sts", new XElement(of + "Cd", "BOOK")),
        new XElement(of + "BookgDt", new XElement(of + "DtTm", line.BookedAt.UtcDateTime)),
        new XElement(of + "AcctSvcrRef", line.Reference),
        // Payments: a credit transfer that we issued, or received, and then perhaps its return.
        new XElement(of + "BkTxCd", new XElement(of + "Domn",
            new XElement(of + "Cd", "PMNT"),
            new XElement(of + "Fmly", new XElement(of + "Cd", line.IsPayers ? "ICDT" : "RCDT"), new XElement(of + "SubFmlyCd", line.WhyBack is null ? "OTHR" : "RRTN")))),
        new XElement(of + "NtryDtls", new XElement(of + "TxDtls",
            new XElement(of + "Refs", new XElement(of + "EndToEndId", payment.EndToEndId), new XElement(of + "UETR", payment.Uetr)),
            line.WhyBack is null ? null : new XElement(of + "RtrInf", new XElement(of + "Rsn", new XElement(of + "Cd", line.WhyBack))))));

    private static string? AccountIn(XElement place, string name) =>
        place.Element(Ordered + name)?.Element(Ordered + "Id") is { } id ? (id.Element(Ordered + "IBAN") ?? id.Element(Ordered + "Othr")!.Element(Ordered + "Id"))!.Value : null;

    /// <summary>A bank is named as in the settings. Banks in Syria have a BIC too, which a real one can add here.</summary>
    private static string? BankIn(XElement place, string name) =>
        place.Element(Ordered + name)?.Element(Ordered + "FinInstnId")!.Element(Ordered + "Othr")?.Element(Ordered + "Id")!.Value;

    private static XElement Account(XNamespace of, string name, string number) =>
        new(of + name, new XElement(of + "Id", new XElement(of + "Othr", new XElement(of + "Id", number))));

    private static XElement Bank(XNamespace of, string name, string id) =>
        new(of + name, new XElement(of + "FinInstnId", new XElement(of + "Othr", new XElement(of + "Id", id))));

    private static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>Both amounts have at most two decimals: the order was checked, and the core system books what was ordered.</summary>
    private static string Text(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
