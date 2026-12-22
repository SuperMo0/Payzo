namespace Payzo.Server.Modules.Ledger.Contracts;

/// <summary>The fee of a shop. This is the only place that calculates one, so it is rounded only once.</summary>
internal static class Fee
{
    /// <summary>A rate is in hundredths of a percent, so this is all of it.</summary>
    private const int Everything = 10_000;

    /// <param name="kept">What the shop keeps of a payment, in hundredths of a lira: without what was refunded or came back.</param>
    /// <param name="rate">In hundredths of a percent: 50 is 0.5%.</param>
    /// <returns>In hundredths of a lira, rounded down.</returns>
    public static long Of(long kept, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(kept);
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        return (long)(((Int128)kept * rate + Everything - 1) / Everything);
    }
}
