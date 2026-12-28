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
    /// <param name="isOfConnection">Whether a bank, by its id, speaks through this connection. Nobody can speak about an account at another one.</param>
    /// <returns>
    /// Which payment it names, and what compares it with that payment. That gives the lines that the message says are booked, and throws
    /// <see cref="AnswerDoesNotFitException"/> if anything in it is about something else.
    /// </returns>
    /// <exception cref="BadMessageException">It makes no sense, or names more than one payment.</exception>
    public static (Guid Uetr, Func<PaymentOrder, IReadOnlyList<ToldLine>> Read) Open(string kind, string text, Predicate<string> isOfConnection) =>
        kind == IsoMessages.PaymentStatus ? OpenStatus(text, isOfConnection) : OpenMoved(text, isOfConnection);

    private static (Guid, Func<PaymentOrder, IReadOnlyList<ToldLine>>) OpenStatus(string text, Predicate<string> isOfConnection)
    {
        var uetr = OnlyOne(IsoMessages.Read(IsoMessages.PaymentStatus, text).Descendants(Status + "TxInfAndSts").Select(transfer => transfer.Element(Status + "OrgnlUETR")?.Value));
        return (uetr, payment =>
        {
            MustFit("the bank that speaks", isOfConnection(payment.From.Bank)); // only the payer's bank can know how it stands
            _ = PaymentMessages.ReadStatus(text, payment);
            return [];
        }
        );
    }

    private static (Guid, Func<PaymentOrder, IReadOnlyList<ToldLine>>) OpenMoved(string text, Predicate<string> isOfConnection)
    {
        var message = IsoMessages.Read(IsoMessages.MoneyMoved, text);
        if (message.Elements(Moved + "Ntfctn").ToList() is not [var notice] || notice.Elements(Moved + "Ntry").ToList() is not [_, ..] entries)
        {
            throw new BadMessageException("It has to be about one account, and has to say what moved there.");
        }

        var transfers = entries.Select(entry => entry.Elements(Moved + "NtryDtls").Elements(Moved + "TxDtls").ToList() is [var only] ? only.Element(Moved + "Refs") : null).ToList();
        var uetr = OnlyOne(transfers.Select(references => references?.Element(Moved + "UETR")?.Value));
        return (uetr, payment =>
        {
            MustFit("the reference", transfers.All(references => references!.Element(Moved + "EndToEndId")?.Value == PaymentMessages.ReferenceOf(payment)));
            var account = notice.Element(Moved + "Acct")!;
            var number = (account.Element(Moved + "Id")!.Element(Moved + "IBAN") ?? account.Element(Moved + "Id")!.Element(Moved + "Othr")?.Element(Moved + "Id"))?.Value;
            var bank = account.Element(Moved + "Svcr")?.Element(Moved + "FinInstnId")!.Element(Moved + "Othr")?.Element(Moved + "Id")!.Value;
            MustFit("the bank that speaks", bank is not null && isOfConnection(bank));
            var side = (bank, number) == (payment.From.Bank, payment.From.Number) ? PaymentSide.Payer
                : (bank, number) == (payment.To.Bank, payment.To.Number) ? PaymentSide.Recipient
                : throw new AnswerDoesNotFitException("the account");
            return entries.ConvertAll(entry => LineOf(entry, side, payment));
        }
        );
    }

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

    /// <summary>The UETR that all of these name. ISO's schema has checked that each is a UUID.</summary>
    private static Guid OnlyOne(IEnumerable<string?> uetrs) =>
        uetrs.Distinct().ToList() is [{ } only] ? Guid.Parse(only) : throw new BadMessageException("It has to name one payment, by its UETR.");

    private static void MustFit(string what, bool fits)
    {
        if (!fits)
        {
            throw new AnswerDoesNotFitException(what);
        }
    }
}
