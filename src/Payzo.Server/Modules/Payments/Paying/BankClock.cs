namespace Payzo.Server.Modules.Payments.Paying;

/// <summary>When something happened, by the books of a bank.</summary>
internal static class BankClock
{
    /// <summary>How far the clock of a bank may be away from ours.</summary>
    private static readonly TimeSpan ClocksDiffer = TimeSpan.FromMinutes(5);

    /// <summary>A bank that says no time, or one that can't be, doesn't get to tell people when something happened. We heard of it now.</summary>
    /// <param name="booked">What the bank says.</param>
    /// <param name="approvedAt">Nothing about the payment can have happened before that.</param>
    public static DateTimeOffset Likely(DateTimeOffset? booked, DateTimeOffset approvedAt, DateTimeOffset now) =>
        Seals.Moment(booked is { } at && at >= approvedAt - ClocksDiffer && at <= now + ClocksDiffer ? at : now);
}
