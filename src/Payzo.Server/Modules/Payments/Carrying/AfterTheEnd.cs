using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>
/// What follows when a bank is asked once more about a payment that has ended. The ending stays, whatever it says, and so do the books. But people
/// have to hear of money that moved since, and of whatever contradicts the ending (ADR 0005).
/// </summary>
internal static class AfterTheEnd
{
    /// <param name="ending">How the payment ended.</param>
    /// <param name="amount">What it was about, in hundredths of a lira.</param>
    /// <param name="payer">The lines in the payer's account. Null if that bank gave no answer that counts.</param>
    /// <param name="recipient">The same for the recipient's.</param>
    /// <returns>All of these lines, each with what is wrong if it is there and nobody has seen it before.</returns>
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
}
