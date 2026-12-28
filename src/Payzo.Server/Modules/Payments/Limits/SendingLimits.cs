using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments.Intents;

namespace Payzo.Server.Modules.Payments.Limits;

/// <summary>Which limit leaves the least. The app has the words for each.</summary>
internal enum SendingLimitKind
{
    Day,
    Month,

    /// <summary>The one for a day that counts only what goes to accounts whose name nobody could check.</summary>
    UncheckedName,
}

/// <param name="Most">How much somebody can send in this time, in hundredths of a lira.</param>
/// <param name="Left">How much of that is left.</param>
/// <param name="RenewsAt">When the next day or month begins, and all of it is there again.</param>
internal sealed record PeriodLimit(long Most, long Left, DateTimeOffset RenewsAt);

/// <summary>How much somebody can send now.</summary>
/// <param name="Left">In hundredths of a lira. It is the smallest of what the limits leave, and a larger payment is refused.</param>
/// <param name="Most">How much the limit that leaves the least allows in all.</param>
/// <param name="Kind">Which one that is.</param>
/// <param name="RenewsAt">When all of that one is there again.</param>
internal sealed record SendingLimit(long Left, long Most, string Currency, SendingLimitKind Kind, DateTimeOffset RenewsAt, PeriodLimit Today, PeriodLimit ThisMonth);

/// <summary>
/// How much one person can send in a day and in a month, from all their accounts together
/// (docs/adr/0005-payments-and-ledger.md). A payment counts on the day on which it was approved, whatever became of it, except
/// if it was refused or all of it came back.
/// </summary>
internal sealed class SendingLimits(PaymentsDbContext database, CurrentCustomer customer, IOptions<PaymentsSettings> settings)
{
    /// <summary>
    /// What the current customer can send, in the current transaction. Whoever saves a payment asks after taking the lock for
    /// this customer's payments. Then nobody else saves one of theirs before that transaction ends.
    /// </summary>
    /// <param name="now">When the payment is approved.</param>
    /// <param name="nameIsChecked">Whether a bank has said whose account it is that gets the money.</param>
    public async Task<SendingLimit> FindAsync(DateTimeOffset now, bool nameIsChecked, CancellationToken cancellationToken)
    {
        // PostgreSQL knows when a day begins in Damascus, also if Syria changes its clocks again. The image that Payzo runs in has
        // no time zones, so .NET would find them on a developer's computer and not there.
        // What counts is said the other way round, so that a new state counts until somebody decides that it doesn't.
        // The payer is named only for speed (PaymentsDbContext.PaymentsOf): this person's next approval waits until this one has ended.
        var sent = await database.Database.SqlQuery<Sent>(
            $"""
            select
              coalesce(sum(amount) filter (where approved_at >= day), 0)::bigint as today,
              coalesce(sum(amount) filter (where approved_at >= day and not name_is_checked), 0)::bigint as today_to_unchecked_names,
              coalesce(sum(amount), 0)::bigint as this_month,
              date_add(day, '1 day', {DamascusTime.Zone}) as day_ends,
              date_add(month, '1 month', {DamascusTime.Zone}) as month_ends
            from (select date_trunc('day', {now}, {DamascusTime.Zone}) as day, date_trunc('month', {now}, {DamascusTime.Zone}) as month) began
            left join payments.payments on customer_id = {customer.Id} and approved_at >= month and state not in ('refused', 'returned')
              and not exists (select from payments.records r where r.payment_id = payments.id and r.amount_back is not null)
            group by day, month
            """).SingleAsync(cancellationToken);

        var most = settings.Value;
        var today = Of(most.MostSentADay, sent.Today, sent.DayEnds);
        var thisMonth = Of(most.MostSentAMonth, sent.ThisMonth, sent.MonthEnds);

        // If two leave the same, the first one here counts. When nothing is left for the month, nobody should wait for tomorrow.
        List<(PeriodLimit Limit, SendingLimitKind Kind)> limits = [(thisMonth, SendingLimitKind.Month), (today, SendingLimitKind.Day)];
        if (!nameIsChecked)
        {
            limits.Add((Of(most.MostSentADayToUncheckedNames, sent.TodayToUncheckedNames, sent.DayEnds), SendingLimitKind.UncheckedName));
        }

        var (least, kind) = limits.MinBy(one => one.Limit.Left);
        return new(least.Left, least.Most, IntentStore.Currency, kind, least.RenewsAt, today, thisMonth);
    }

    /// <summary>Never less than nothing, also if the limit was higher when the person sent this.</summary>
    private static PeriodLimit Of(long most, long sent, DateTimeOffset ends) => new(most, Math.Max(0, most - sent), ends);

    private sealed record Sent(long Today, long TodayToUncheckedNames, long ThisMonth, DateTimeOffset DayEnds, DateTimeOffset MonthEnds);
}
