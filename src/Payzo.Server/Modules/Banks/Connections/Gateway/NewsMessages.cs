using System.Xml;
using System.Xml.Linq;
using BankMessages;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// Reads what a bank says by itself about one payment: <c>camt.054</c> for money that has moved in an account, and <c>pain.002</c> for how the
/// payment stands.
/// </summary>
internal static class NewsMessages
{
    private static readonly XNamespace Status = IsoMessages.NamespaceOf(IsoMessages.PaymentStatus);
    private static readonly XNamespace Moved = IsoMessages.NamespaceOf(IsoMessages.MoneyMoved);

    /// <summary>There is no other kind that a bank can send by itself.</summary>
    public static bool IsKnown(string? kind) => kind is IsoMessages.MoneyMoved or IsoMessages.PaymentStatus;

    /// <param name="kind">One of the two.</param>
    /// <param name="text">What the bank has signed.</param>
    /// <returns>The payment that all of it names. ISO's schema has checked that it is a UUID.</returns>
    /// <exception cref="BadMessageException">It makes no sense, or names more than one payment.</exception>
    public static Guid UetrOf(string kind, string text)
    {
        var message = IsoMessages.Read(kind, text);
        var uetrs = kind == IsoMessages.PaymentStatus
            ? message.Descendants(Status + "TxInfAndSts").Select(transfer => transfer.Element(Status + "OrgnlUETR")?.Value)
            : message.Descendants(Moved + "Ntry").Select(entry => ReferenceIn(entry, "UETR"));
        return uetrs.Distinct().ToList() is [{ } only] ? Guid.Parse(only) : throw new BadMessageException("It has to name one payment, by its UETR.");
    }

    /// <summary>Compares all of a message with the payment that it names.</summary>
    /// <param name="isOfConnection">Whether a bank, by its id, speaks through this connection. Nobody can speak about an account at another one.</param>
    /// <returns>The lines that the message says are booked. None, if it says how the payment stands.</returns>
    /// <exception cref="AnswerDoesNotFitException">Something in it is about something else.</exception>
    /// <inheritdoc cref="UetrOf" />
    public static IReadOnlyList<ToldLine> LinesOf(string kind, string text, PaymentOrder payment, Predicate<string> isOfConnection)
    {
        if (kind == IsoMessages.PaymentStatus)
        {
            MustFit("the bank that speaks", isOfConnection(payment.From.Bank)); // only the payer's bank can know how it stands
            _ = PaymentMessages.ReadStatus(text, payment);
            return [];
        }

        if (IsoMessages.Read(kind, text).Elements(Moved + "Ntfctn").ToList() is not [var notice])
        {
            throw new BadMessageException("It has to be about one account.");
        }

        var (account, entries) = (notice.Element(Moved + "Acct")!, notice.Elements(Moved + "Ntry").ToList());
        MustFit("the reference", entries.All(entry => ReferenceIn(entry, "EndToEndId") == PaymentMessages.ReferenceOf(payment)));
        var number = (account.Element(Moved + "Id")!.Element(Moved + "IBAN") ?? account.Element(Moved + "Id")!.Element(Moved + "Othr")?.Element(Moved + "Id"))?.Value;
        var bank = account.Element(Moved + "Svcr")?.Element(Moved + "FinInstnId")!.Element(Moved + "Othr")?.Element(Moved + "Id")!.Value;
        MustFit("the bank that speaks", bank is not null && isOfConnection(bank));
        var side = (bank, number) == (payment.From.Bank, payment.From.Number) ? PaymentSide.Payer
            : (bank, number) == (payment.To.Bank, payment.To.Number) ? PaymentSide.Recipient
            : throw new AnswerDoesNotFitException("the account");
        return entries.ConvertAll(entry => LineOf(entry, side, payment));
    }

    /// <returns>Null if the line doesn't have it, or is about several transfers.</returns>
    private static string? ReferenceIn(XElement entry, string name) =>
        entry.Elements(Moved + "NtryDtls").Elements(Moved + "TxDtls").ToList() is [var only] ? only.Element(Moved + "Refs")?.Element(Moved + name)?.Value : null;

    private static ToldLine LineOf(XElement entry, PaymentSide side, PaymentOrder payment)
    {
        var amount = entry.Element(Moved + "Amt")!;
        MustFit("the currency", amount.Attribute("Ccy")!.Value == Lira.Currency);
        var hundredths = Lira.ToHundredths(XmlConvert.ToDecimal(amount.Value), Lira.Currency);
        var isOut = entry.Element(Moved + "CdtDbtInd")!.Value == "DBIT";
        // The whole of it goes to the other account, and any part of it can come back.
        MustFit("the amount", isOut == (side == PaymentSide.Payer) ? hundredths == payment.Amount : hundredths > 0 && hundredths <= payment.Amount);
        var reference = entry.Element(Moved + "AcctSvcrRef")?.Value ?? throw new BadMessageException("A line has no reference of the bank.");
        return new(side, reference, isOut ? -hundredths : hundredths);
    }

    private static void MustFit(string what, bool fits)
    {
        if (!fits)
        {
            throw new AnswerDoesNotFitException(what);
        }
    }
}
