using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;

namespace BankGateway.Messages;

/// <summary>
/// Reads an instruction from <c>pain.001</c>, says how it stands with <c>pain.002</c>, and what was booked with
/// <c>camt.052</c>.
/// </summary>
internal static class PaymentMessages
{
    private static readonly XNamespace Ordered = IsoMessages.NamespaceOf(IsoMessages.PaymentOrder);
    private static readonly XNamespace Status = IsoMessages.NamespaceOf(IsoMessages.PaymentStatus);
    private static readonly XNamespace Lines = IsoMessages.NamespaceOf(IsoMessages.PaymentLines);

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
        var reports = new List<XElement>();
        if (payment.FromBank == bank)
        {
            reports.Add(Report(payment.FromAccount, booking?.LineReference, isOut: true, back => back.LineReference));
        }

        if (payment.ToBank == bank)
        {
            reports.Add(Report(payment.ToAccount, booking?.ArrivalReference, isOut: false, back => back.WithdrawalReference));
        }

        return IsoMessages.Write(
            IsoMessages.PaymentLines,
            new XElement(Lines + "BkToCstmrAcctRpt",
                new XElement(Lines + "GrpHdr", new XElement(Lines + "MsgId", NewId()), new XElement(Lines + "CreDtTm", now.UtcDateTime)),
                reports));

        // The money, and then what came back of it, which goes the other way.
        XElement Report(string account, string? reference, bool isOut, Func<BookedReturn, string?> referenceOf) => new(
            Lines + "Rpt",
            new XElement(Lines + "Id", NewId()),
            Account(Lines, "Acct", account),
            booking is null || reference is null ? null : Line(reference, booking.Amount, booking.BookedAt, isDebit: isOut, isOut, whyBack: null),
            from back in booking?.Returns ?? []
            let own = referenceOf(back)
            where own is not null
            select Line(own, back.Amount, back.BookedAt, isDebit: !isOut, isOut, back.Reason));

        XElement Line(string reference, decimal amount, DateTimeOffset at, bool isDebit, bool isOut, string? whyBack) => new(
            Lines + "Ntry",
            new XElement(Lines + "Amt", new XAttribute("Ccy", booking!.Currency), Text(amount)),
            new XElement(Lines + "CdtDbtInd", isDebit ? "DBIT" : "CRDT"),
            new XElement(Lines + "Sts", new XElement(Lines + "Cd", "BOOK")),
            new XElement(Lines + "BookgDt", new XElement(Lines + "DtTm", at.UtcDateTime)),
            new XElement(Lines + "AcctSvcrRef", reference),
            // Payments: a credit transfer that we issued, or received, and then perhaps its return.
            new XElement(Lines + "BkTxCd", new XElement(Lines + "Domn",
                new XElement(Lines + "Cd", "PMNT"),
                new XElement(Lines + "Fmly", new XElement(Lines + "Cd", isOut ? "ICDT" : "RCDT"), new XElement(Lines + "SubFmlyCd", whyBack is null ? "OTHR" : "RRTN")))),
            new XElement(Lines + "NtryDtls", new XElement(Lines + "TxDtls",
                new XElement(Lines + "Refs", new XElement(Lines + "EndToEndId", payment.EndToEndId), new XElement(Lines + "UETR", payment.Uetr)),
                whyBack is null || isOut ? null : new XElement(Lines + "RtrInf", new XElement(Lines + "Rsn", new XElement(Lines + "Cd", whyBack))))));
    }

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
