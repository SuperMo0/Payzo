using BankMessages;

namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>
/// Turns the decimal amounts of banks into whole hundredths of a lira. Only a connection does that, and nothing else in
/// Payzo knows an amount as a decimal.
/// </summary>
internal static class Lira
{
    /// <summary>The new lira. The old one had the same code and was worth a hundredth of it (ADR 0004).</summary>
    public const string Currency = "SYP";

    /// <exception cref="BadMessageException">It is another currency, a part of a hundredth, or more than there can be.</exception>
    public static long ToHundredths(decimal amount, string currency)
    {
        if (currency != Currency)
        {
            throw new BadMessageException("It is in another currency.");
        }

        var hundredths = amount * 100; // exact, because a decimal has room for 28 digits and ISO allows 18
        return decimal.IsInteger(hundredths) && hundredths is >= long.MinValue and <= long.MaxValue
            ? (long)hundredths
            : throw new BadMessageException("The amount is no whole number of hundredths, or out of all bounds.");
    }

    /// <summary>The other way round, for what Payzo writes to a bank.</summary>
    public static decimal FromHundredths(long hundredths) => hundredths / 100m; // exact, for the same reason
}
