using StackExchange.Redis;

namespace Payzo.Server.Operations;

/// <param name="What">What is counted, and for whom. Never with personal data in it: use a keyed hash.</param>
/// <param name="Most">How many there can be in one window.</param>
/// <param name="Window">How long a window lasts.</param>
/// <param name="Amount">How many this one counts for: for money, how much it costs.</param>
internal readonly record struct Quota(string What, long Most, TimeSpan Window, long Amount = 1);

/// <param name="Counter">Where it was counted.</param>
/// <param name="IsAllowed">Whether there was room for it.</param>
/// <param name="Most">How many there can be in one window.</param>
/// <param name="Left">How many more there can be in this window.</param>
/// <param name="EndsIn">How long until the next window, which starts from zero.</param>
/// <param name="Amount">How many this one counted for.</param>
internal sealed record RateLimit(string Counter, bool IsAllowed, long Most, long Left, TimeSpan EndsIn, long Amount = 1);

/// <summary>
/// Counts how often something happens, in Redis, so all copies of the server count together. Each window of the
/// clock, such as each hour, has a counter of its own. Requests at the same moment can't get past the limit.
/// </summary>
/// <remarks>
/// Before a phone number is proven, tell nobody more than when the window ends: how many are left shows a stranger
/// whether somebody used Payzo.
/// </remarks>
internal sealed class RateLimits(IConnectionMultiplexer redis, TimeProvider time)
{
    /// <param name="what">What is counted, and for whom. Never with personal data in it: use a keyed hash.</param>
    /// <param name="most">How many there can be in one window.</param>
    /// <param name="window">How long a window lasts.</param>
    public Task<RateLimit> TakeAsync(string what, long most, TimeSpan window) => TakeAsync(new(what, most, window));

    public async Task<RateLimit> TakeAsync(Quota quota)
    {
        var now = time.GetUtcNow();
        var counter = CounterOf(quota, now);
        var transaction = redis.GetDatabase().CreateTransaction();
        var counting = transaction.StringIncrementAsync(counter, quota.Amount);
        _ = transaction.KeyExpireAsync(counter, quota.Window);
        await transaction.ExecuteAsync();

        var limit = LimitOf(quota, now, before: await counting - quota.Amount);
        if (!limit.IsAllowed)
        {
            await GiveBackAsync(limit);
        }

        return limit;
    }

    /// <summary>Counts for all of these, or for none.</summary>
    /// <param name="quotas">The longest window first: whoever is refused then hears the longest wait.</param>
    /// <returns>All of them, or only the one that had no room.</returns>
    public async Task<RateLimit[]> TakeAllAsync(params Quota[] quotas)
    {
        var taken = new List<RateLimit>();
        foreach (var quota in quotas)
        {
            var limit = await TakeAsync(quota);
            if (!limit.IsAllowed)
            {
                await GiveBackAsync(taken);
                return [limit];
            }

            taken.Add(limit);
        }

        return [.. taken];
    }

    /// <summary>
    /// Says for each of these whether there is room and how much is left, without counting anything.
    /// </summary>
    public async Task<RateLimit[]> LookAsync(params Quota[] quotas)
    {
        var now = time.GetUtcNow();
        var limits = new List<RateLimit>();
        foreach (var quota in quotas)
        {
            var before = (long)await redis.GetDatabase().StringGetAsync(CounterOf(quota, now));
            limits.Add(LimitOf(quota, now, before) with { Left = Math.Max(0, quota.Most - before) });
        }

        return [.. limits];
    }

    /// <summary>For something that was counted and then didn't happen.</summary>
    public Task GiveBackAsync(RateLimit limit) => GiveBackAsync(limit.Counter, limit.Amount);

    public async Task GiveBackAsync(IEnumerable<RateLimit> limits)
    {
        foreach (var limit in limits)
        {
            await GiveBackAsync(limit);
        }
    }

    /// <summary>For something whose real amount is known only later. A negative one counts for more than before.</summary>
    /// <param name="counter">The <see cref="RateLimit.Counter"/> that counted it.</param>
    /// <param name="amount">How much of it to take back.</param>
    public async Task GiveBackAsync(string counter, long amount)
    {
        // Only while it is still there: a new one would never end.
        var transaction = redis.GetDatabase().CreateTransaction();
        transaction.AddCondition(Condition.KeyExists(counter));
        _ = transaction.StringDecrementAsync(counter, amount);
        await transaction.ExecuteAsync();
    }

    /// <summary>The counter that was in use at this time.</summary>
    public static string CounterOf(Quota quota, DateTimeOffset at) => $"rate-limit:{quota.What}:{at.UtcTicks / quota.Window.Ticks}";

    private static RateLimit LimitOf(Quota quota, DateTimeOffset now, long before)
    {
        var count = before + quota.Amount;
        var endsIn = TimeSpan.FromTicks(quota.Window.Ticks - (now.UtcTicks % quota.Window.Ticks));
        return new(CounterOf(quota, now), count <= quota.Most, quota.Most, Math.Max(0, quota.Most - count), endsIn, quota.Amount);
    }
}
