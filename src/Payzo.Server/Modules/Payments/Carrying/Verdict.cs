using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>What follows from the banks' answers.</summary>
/// <param name="State">How the payment stands now.</param>
/// <param name="Reason">Why it was refused or came back.</param>
/// <param name="Report">What people have to look at, if there is anything.</param>
internal readonly record struct Verdict(PaymentState State, PaymentReason? Reason = null, ReportReason? Report = null)
{
    /// <summary>
    /// The table "What the bank must have said" of ADR 0005, row by row. The first row that fits counts. It knows nothing
    /// about time, and it never sees anything but signed answers to our own questions.
    /// </summary>
    /// <param name="now">How the payment stood until now.</param>
    /// <param name="hasLeft">Whether it was settled before. Then the money has left, and nobody can refuse it any more.</param>
    /// <param name="amount">What it is about, in hundredths of a lira.</param>
    /// <param name="payer">What the payer's bank says, with the lines in the payer's account. It has to know the payment.</param>
    /// <param name="arrived">The lines in the recipient's account, if that bank was asked and answered. Null if we don't know.</param>
    public static Verdict Of(PaymentState now, bool hasLeft, long amount, PaymentAtBank payer, IReadOnlyList<LineAtBank>? arrived = null)
    {
        LineAtBank[] left = [.. payer.Lines.Where(line => line.Amount < 0)];
        var back = payer.Lines.Where(line => line.Amount > 0).Sum(line => (decimal)line.Amount); // no number of lines is too much for that
        var leftOnce = left is [var only] && only.Amount == -amount;
        // The other bank can have sent it back again by now. That doesn't change that it arrived.
        LineAtBank[]? came = arrived is null ? null : [.. arrived.Where(line => line.Amount > 0)];
        var arrivedOnce = came is [var one] && one.Amount == amount;
        var isRefusal = payer.Says == BankSays.Refused;

        // 1. ACCC, and one line out of exactly the amount. 2. Any but a refusal, one line out, and one line in at the other bank.
        if (leftOnce && (payer.Says == BankSays.Arrived || (!isRefusal && arrivedOnce)))
        {
            return new(PaymentState.Completed); // what is back already is booked after that (AfterTheEnd)
        }

        // 3. RJCT or CANC, and no line at all.
        if (isRefusal && payer.Lines is [])
        {
            return hasLeft ? new(PaymentState.Checking, Report: ReportReason.Contradiction) : new(PaymentState.Refused, ReasonOf(payer.Why));
        }

        // 4. Any, one line out, and all of it back.
        if (leftOnce && back == amount)
        {
            // The line itself says it best. The status can still be from before the money came back.
            var why = payer.Lines.Select(line => line.WhyBack).FirstOrDefault(one => one != WhyRefused.Other);
            return new(PaymentState.Returned, ReasonOf(why == WhyRefused.Other ? payer.Why : why));
        }

        // A bank that is stuck, or that says something we don't know, is something for people, whatever else is true.
        ReportReason? report = payer.Says switch
        {
            BankSays.Blocked => ReportReason.Blocked,
            BankSays.Unknown => ReportReason.UnknownCode,
            _ => null,
        };

        // 5. ACSC, or any but a refusal once it is settled, one line out, and nothing back.
        if (leftOnce && back == 0 && (payer.Says == BankSays.Settled || (now == PaymentState.Settled && !isRefusal)))
        {
            return new(PaymentState.Settled, Report: report);
        }

        // 6. Everything else. A part that came back can still become all of it, so that alone is no reason for a report.
        var linesFit = left is []
            ? back == 0 && payer.Says != BankSays.Arrived && came is null or []
            : leftOnce && back <= amount && (came is null or [] || arrivedOnce);
        return new(PaymentState.Checking, Report: report ?? (linesFit ? null : ReportReason.LinesDoNotFit));
    }

    /// <summary>What the person reads about it.</summary>
    public static PaymentReason ReasonOf(WhyRefused why) => why switch
    {
        WhyRefused.NotEnoughMoney => PaymentReason.NotEnoughMoney,
        WhyRefused.OverBankLimit => PaymentReason.OverBankLimit,
        WhyRefused.AccountNotUsable => PaymentReason.AccountNotUsable,
        _ => PaymentReason.Other,
    };
}
