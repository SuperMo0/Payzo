using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BankMessages;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// Orders a payment with <c>pain.001</c>, and reads how it stands from <c>pain.002</c> and <c>camt.052</c>. A bank's answer
/// counts only if everything in it fits the payment: both references, both accounts, the amount and the currency.
/// </summary>
internal static class PaymentMessages
{
    private static readonly XNamespace Ordered = IsoMessages.NamespaceOf(IsoMessages.PaymentOrder);
    private static readonly XNamespace Status = IsoMessages.NamespaceOf(IsoMessages.PaymentStatus);
    private static readonly XNamespace Lines = IsoMessages.NamespaceOf(IsoMessages.PaymentLines);

    /// <summary>What the bank calls the payment. ISO has room for 35 characters, so it has no hyphens.</summary>
    public static string ReferenceOf(PaymentOrder payment) => payment.Id.ToString("N");

    /// <param name="id">The number of this message. A repeat has another one, and the same content.</param>
    public static string WriteOrder(string id, PaymentOrder payment, DateTimeOffset now) => IsoMessages.Write(
        IsoMessages.PaymentOrder,
        new XElement(Ordered + "CstmrCdtTrfInitn",
            new XElement(Ordered + "GrpHdr",
                new XElement(Ordered + "MsgId", id),
                new XElement(Ordered + "CreDtTm", now.UtcDateTime),
                new XElement(Ordered + "Authstn", new XElement(Ordered + "Prtry", ApprovalOf(payment))),
                new XElement(Ordered + "NbOfTxs", 1),
                new XElement(Ordered + "InitgPty")), // the envelope says who it is
            new XElement(Ordered + "PmtInf",
                new XElement(Ordered + "PmtInfId", ReferenceOf(payment)),
                new XElement(Ordered + "PmtMtd", "TRF"),
                new XElement(Ordered + "ReqdExctnDt", new XElement(Ordered + "DtTm", now.UtcDateTime)),
                new XElement(Ordered + "Dbtr"), // the bank knows who that is
                Account("DbtrAcct", payment.From),
                Bank("DbtrAgt", payment.From),
                new XElement(Ordered + "CdtTrfTxInf",
                    new XElement(Ordered + "PmtId", new XElement(Ordered + "EndToEndId", ReferenceOf(payment)), new XElement(Ordered + "UETR", payment.Uetr)),
                    new XElement(Ordered + "Amt", new XElement(Ordered + "InstdAmt", new XAttribute("Ccy", Lira.Currency), Lira.FromHundredths(payment.Amount).ToString("0.00", CultureInfo.InvariantCulture))),
                    Bank("CdtrAgt", payment.To),
                    Account("CdtrAcct", payment.To)))));

    /// <summary>
    /// What the bank hears about the approval. For a PIN that is all, because there is no proof that it could check. And it never reads of a passkey without
    /// the proof.
    /// </summary>
    private static string ApprovalOf(PaymentOrder payment) =>
        string.Create(CultureInfo.InvariantCulture, $"{(ProofOf(payment) is null ? "Passkey" : "Passkey")} checked at {payment.ApprovedAt.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}");

    /// <summary>
    /// The proof for Face ID and fingerprints, which goes along beside the order (docs/adr/0004-bank-connection.md): what the phone signed, and the two things that the
    /// bank needs for working out the hash and doesn't find in <c>pain.001</c>, the fee and the salt.
    /// </summary>
    /// <returns>Null for a PIN.</returns>
    /// <exception cref="InvalidOperationException">There is no proof any more. The bank must never read that there was one.</exception>
    public static PayerApproval? ProofOf(PaymentOrder payment) => payment switch
    {
        { ApprovedWith: ApprovedWith.Pin } => null,
        { Signed: { } signed } => new(
            signed.Id, signed.PublicKey, signed.ClientDataJSON, signed.AuthenticatorData, signed.Signature, signed.Salt, PaymentTerms.TextOf(payment.Fee)),
        _ => throw new InvalidOperationException("What the phone signed isn't there any more, so this order can't go out."),
    };

    /// <summary>Reads how the payer's bank says that a payment stands.</summary>
    /// <param name="status">The <c>pain.002</c>.</param>
    /// <param name="payment">What it has to be about.</param>
    /// <returns>ISO's code, and every reason in the message. For one without a code of ISO, <see cref="PaymentCodes.InOwnWords"/>.</returns>
    /// <exception cref="BadMessageException">It makes no sense.</exception>
    /// <exception cref="AnswerDoesNotFitException">It is about something else than this payment.</exception>
    public static (string Code, IReadOnlyList<string> Reasons) ReadStatus(string status, PaymentOrder payment)
    {
        var message = IsoMessages.Read(IsoMessages.PaymentStatus, status);
        if (message.Elements(Status + "OrgnlPmtInfAndSts").Elements(Status + "TxInfAndSts").ToList() is not [var transfer]
            || Find(transfer, Status, "TxSts") is not { } code)
        {
            throw new BadMessageException("It doesn't say how one payment stands.");
        }

        var original = transfer.Element(Status + "OrgnlTxRef");
        MustFit("the reference", Find(transfer, Status, "OrgnlEndToEndId")?.Value, ReferenceOf(payment));
        MustFit("the UETR", Find(transfer, Status, "OrgnlUETR")?.Value, payment.Uetr.ToString());
        MustFit("the payer's account", AccountIn(original?.Element(Status + "DbtrAcct"), Status), payment.From.Number);
        MustFit("the payer's bank", Find(original, Status, "DbtrAgt", "FinInstnId", "Othr", "Id")?.Value, payment.From.Bank);
        MustFit("the recipient's account", AccountIn(original?.Element(Status + "CdtrAcct"), Status), payment.To.Number);
        MustFit("the recipient's bank", Find(original, Status, "CdtrAgt", "FinInstnId", "Othr", "Id")?.Value, payment.To.Bank);
        MustFit("the amount", Find(original, Status, "Amt", "InstdAmt") is { } amount ? $"{AmountIn(amount)}" : null, $"{payment.Amount}");
        // A bank can give several, also beside the status of the whole message, which is about this one payment.
        return (code.Value, [.. message.Descendants(Status + "StsRsnInf").Select(reason => Find(reason, Status, "Rsn", "Cd")?.Value ?? PaymentCodes.InOwnWords)]);
    }

    /// <summary>Reads what a bank booked for a payment in one account.</summary>
    /// <param name="lines">The <c>camt.052</c>.</param>
    /// <param name="account">The account of this payment at this bank. Lines in the other one count only from the other bank.</param>
    /// <inheritdoc cref="ReadStatus" />
    public static IReadOnlyList<LineAtBank> ReadLines(string lines, PaymentOrder payment, AccountAtBank account)
    {
        var found = new List<LineAtBank>();
        foreach (var report in IsoMessages.Read(IsoMessages.PaymentLines, lines).Elements(Lines + "Rpt"))
        {
            var number = AccountIn(report.Element(Lines + "Acct"), Lines);
            if (number != payment.From.Number && number != payment.To.Number)
            {
                throw new AnswerDoesNotFitException("an account");
            }

            foreach (var entry in report.Elements(Lines + "Ntry"))
            {
                if (entry.Elements(Lines + "NtryDtls").Elements(Lines + "TxDtls").ToList() is not [var transfer] || Find(entry, Lines, "AcctSvcrRef") is not { } reference)
                {
                    throw new BadMessageException("A line has no reference of the bank, or is about more than one payment.");
                }

                MustFit("the reference of a line", Find(transfer, Lines, "Refs", "EndToEndId")?.Value, ReferenceOf(payment));
                MustFit("the UETR of a line", Find(transfer, Lines, "Refs", "UETR")?.Value, payment.Uetr.ToString());
                var amount = AmountIn(entry.Element(Lines + "Amt")!);
                // One that is only announced can still go away again.
                if (number == account.Number && Find(entry, Lines, "Sts", "Cd")?.Value == "BOOK")
                {
                    found.Add(new(
                        reference.Value, entry.Element(Lines + "CdtDbtInd")!.Value == "DBIT" ? -amount : amount, TimeIn(Find(entry, Lines, "BookgDt", "DtTm")),
                        PaymentCodes.WhyBack(Find(transfer, Lines, "RtrInf", "Rsn", "Cd")?.Value)));
                }
            }
        }

        return found;
    }

    private static void MustFit(string what, string? said, string expected)
    {
        if (said != expected)
        {
            throw new AnswerDoesNotFitException(what);
        }
    }

    /// <summary>ISO allows times that .NET has no room for, such as one in the year 1 in Damascus. It is as if the bank had said none.</summary>
    private static DateTimeOffset? TimeIn(XElement? time)
    {
        try
        {
            return time is null ? null : XmlConvert.ToDateTimeOffset(time.Value);
        }
        catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static long AmountIn(XElement amount) => Lira.ToHundredths(XmlConvert.ToDecimal(amount.Value), amount.Attribute("Ccy")!.Value);

    private static string? AccountIn(XElement? account, XNamespace of) => (Find(account, of, "Id", "IBAN") ?? Find(account, of, "Id", "Othr", "Id"))?.Value;

    private static XElement? Find(XElement? start, XNamespace of, params string[] path) => path.Aggregate(start, (place, name) => place?.Element(of + name));

    private static XElement Account(string name, AccountAtBank account) => new(
        Ordered + name,
        new XElement(Ordered + "Id", new XElement(Ordered + "Othr", new XElement(Ordered + "Id", account.Number))),
        new XElement(Ordered + "Ccy", Lira.Currency));

    private static XElement Bank(string name, AccountAtBank account) =>
        new(Ordered + name, new XElement(Ordered + "FinInstnId", new XElement(Ordered + "Othr", new XElement(Ordered + "Id", account.Bank))));
}

/// <summary>
/// A signed answer that is about something else than what we asked. It never says what was in it, so it can go into a log.
/// </summary>
internal sealed class AnswerDoesNotFitException(string what) : Exception($"In the bank's answer, {what} isn't that of the payment.");
