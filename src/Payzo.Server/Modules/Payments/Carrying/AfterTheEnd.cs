using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>
/// What follows from a bank's answer once a payment has ended. The ending stays, whatever it says, and so do the books. But people have to hear of
/// money that moved since, and of whatever contradicts the ending (ADR 0005).
/// </summary>
internal static class AfterTheEnd
{
    /// <summary>Judges what the banks have booked, also what they show at the moment in which the payment ends.</summary>
    /// <param name="ending">How the payment ended.</param>
    /// <param name="amount">What it was about, in hundredths of a lira.</param>
    /// <param name="payer">The lines in the payer's account. Null if that bank gave no answer that counts.</param>
    /// <param name="recipient">The same for the recipient's.</param>
    /// <returns>All of these lines, each with what is wrong if it is there.</returns>
    public static IReadOnlyList<SeenLine> Of(PaymentState ending, long amount, IReadOnlyList<LineAtBank>? payer, IReadOnlyList<LineAtBank>? recipient)
    {
        return [.. Judge(PaymentSide.Payer, payer ?? [], way: -1), .. Judge(PaymentSide.Recipient, recipient ?? [], way: 1)];

        // The way is that of the payment: out of the payer's account, and into the recipient's.
        IEnumerable<SeenLine> Judge(PaymentSide side, IReadOnlyList<LineAtBank> lines, int way)
        {
            var isOnce = lines.Where(line => Math.Sign(line.Amount) == way).ToList() is [var only] && only.Amount == way * amount;
            var isAllBack = lines.Sum(line => (decimal)line.Amount) == 0;
            return lines.Select(line => new SeenLine(side, line, ending switch
            {
                PaymentState.Refused => ReportReason.Contradiction,
                PaymentState.Returned => isAllBack ? null : ReportReason.Contradiction,
                _ => Math.Sign(line.Amount) != way ? ReportReason.CameBackAfterTheEnd : isOnce ? null : ReportReason.Contradiction,
            }));
        }
    }

    /// <summary>
    /// The lines alone don't say everything: a bank that had refused a payment can say that it is at it now, before any money has moved, and by then
    /// the payer may have paid again.
    /// </summary>
    /// <param name="says">How the payer's bank says that the payment stands now. It has to know the payment.</param>
    /// <returns>What is wrong with that, if anything is. After a return, a bank can say any of these.</returns>
    public static ReportReason? Of(PaymentState ending, BankSays says) => (ending, says) switch
    {
        (PaymentState.Refused, not BankSays.Refused) or (PaymentState.Completed, BankSays.Refused) => ReportReason.Contradiction,
        (PaymentState.Completed, BankSays.Blocked) => ReportReason.Blocked,
        (PaymentState.Completed, BankSays.Unknown) => ReportReason.UnknownCode,
        _ => null,
    };
}
