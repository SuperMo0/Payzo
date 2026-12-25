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
/// <param name="Window">How long a window lasts.</param>
/// <param name="Amount">How many this one counted for.</param>
internal sealed record RateLimit(string Counter, bool IsAllowed, long Most, long Left, TimeSpan EndsIn, TimeSpan Window, long Amount = 1)
{
    /// <summary>Whether it is this one that was counted. For whoever has taken from several, and hears only of the one that had no room.</summary>
    public bool IsOf(Quota quota) => Counter.StartsWith(RateLimits.CountersOf(quota), StringComparison.Ordinal);

    /// <summary>
    /// Tells somebody who is signed in how much is left, in the headers of the draft standard for that
    /// (docs/agents/standards.md). A request that counts for several limits has a line for each. Never use it before a phone
    /// number is proven.
    /// </summary>
    /// <param name="context">The request that was counted.</param>
    /// <param name="name">What the limit is about, such as <c>bank-links</c>.</param>
    public void TellSignedInPerson(HttpContext context, string name)
    {
        context.Response.Headers.Append("RateLimit-Policy", $"\"{name}\";q={Most};w={(int)Window.TotalSeconds}");
        context.Response.Headers.Append("RateLimit", $"\"{name}\";r={Left};t={(int)Math.Ceiling(EndsIn.TotalSeconds)}");
    }
}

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
    // It runs as one step, also when many requests arrive at the same moment. So none of them takes a place for a moment
    // that it then can't use, and another one could have had. For each counter it gets the amount, the most and the window.
    private const string Take =
        """
        for i = 1, #KEYS do
          local count = tonumber(redis.call('GET', KEYS[i]) or '0') + tonumber(ARGV[i * 3 - 2])
          if count > tonumber(ARGV[i * 3 - 1]) then return { i, count } end
        end
        local counts = { 0 }
        for i = 1, #KEYS do
          counts[i + 1] = redis.call('INCRBY', KEYS[i], ARGV[i * 3 - 2])
          redis.call('PEXPIRE', KEYS[i], ARGV[i * 3])
        end
        return counts
        """;

    /// <summary>
    /// The same for things that count only once in a window, such as each person that somebody looks up. The counter is then a
    /// set of what was there already, and how many are in it is the count.
    /// </summary>
    private const string TakeOnce =
        """
        if redis.call('SISMEMBER', KEYS[1], ARGV[1]) == 0 then
          if redis.call('SCARD', KEYS[1]) >= tonumber(ARGV[2]) then return { 0, redis.call('SCARD', KEYS[1]) } end
          redis.call('SADD', KEYS[1], ARGV[1])
          redis.call('PEXPIRE', KEYS[1], ARGV[3])
        end
        return { 1, redis.call('SCARD', KEYS[1]) }
        """;

    /// <summary>
    /// Only while the counter is still there: a new one would never end. It is a script, because a transaction with a
    /// condition does nothing at all, and doesn't say so, when another copy of the server counts at the same moment.
    /// </summary>
    private const string GiveBack = "if redis.call('EXISTS', KEYS[1]) == 1 then redis.call('DECRBY', KEYS[1], ARGV[1]) end";

    /// <summary>The first who asks for it gets it, and everybody after them finds nothing.</summary>
    private const string GiveBackReceipt =
        """
        local counters = redis.call('GETDEL', KEYS[1])
        if not counters then return end
        for counter, amount in string.gmatch(counters, '(%S+) (%S+)') do
          if redis.call('EXISTS', counter) == 1 then redis.call('DECRBY', counter, amount) end
        end
        """;

    /// <summary>No window is longer, so after that there is nothing left to give back.</summary>
    private static readonly TimeSpan LongestWindow = TimeSpan.FromDays(1);

    /// <param name="what">What is counted, and for whom. Never with personal data in it: use a keyed hash.</param>
    /// <param name="most">How many there can be in one window.</param>
    /// <param name="window">How long a window lasts.</param>
    public Task<RateLimit> TakeAsync(string what, long most, TimeSpan window) => TakeAsync(new(what, most, window));

    public async Task<RateLimit> TakeAsync(Quota quota) => (await TakeAllAsync(quota))[0];

    /// <summary>Counts something only if it wasn't counted in this window before.</summary>
    /// <param name="quota">What is counted, and how much of it there can be.</param>
    /// <param name="which">Says which one it is. Never with personal data in it: use a keyed hash.</param>
    public async Task<RateLimit> TakeOnceAsync(Quota quota, string which)
    {
        var now = time.GetUtcNow();
        var answer = (long[])(await redis.GetDatabase().ScriptEvaluateAsync(
            TakeOnce, [CounterOf(quota, now)], [which, quota.Most, (long)quota.Window.TotalMilliseconds]))!;
        return LimitOf(quota, now, answer[1]) with { IsAllowed = answer[0] == 1 };
    }

    /// <summary>Counts for all of these, or for none.</summary>
    /// <param name="quotas">The longest window first: whoever is refused then hears the longest wait.</param>
    /// <returns>All of them, or only the first that had no room.</returns>
    public async Task<RateLimit[]> TakeAllAsync(params Quota[] quotas)
    {
        var now = time.GetUtcNow();
        var counts = (long[])(await redis.GetDatabase().ScriptEvaluateAsync(
            Take,
            [.. quotas.Select(quota => (RedisKey)CounterOf(quota, now))],
            [.. quotas.SelectMany(quota => (RedisValue[])[quota.Amount, quota.Most, (long)quota.Window.TotalMilliseconds])]))!;
        return counts is [0, .. var taken]
            ? [.. quotas.Zip(taken, (quota, count) => LimitOf(quota, now, count))]
            : [LimitOf(quotas[counts[0] - 1], now, counts[1])];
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
            limits.Add(LimitOf(quota, now, before + quota.Amount) with { Left = Math.Max(0, quota.Most - before) });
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
    public Task GiveBackAsync(string counter, long amount) => redis.GetDatabase().ScriptEvaluateAsync(GiveBack, [counter], [amount]);

    /// <summary>
    /// Notes what was counted, for something that is known only later and by several: a code can turn out to be the owner's,
    /// or never to have arrived, or both.
    /// </summary>
    public Task KeepReceiptAsync(Guid receipt, IEnumerable<RateLimit> limits) => redis.GetDatabase().StringSetAsync(
        KeyOf(receipt), string.Join(' ', limits.Select(limit => $"{limit.Counter} {limit.Amount}")), LongestWindow);

    /// <summary>Gives back what this receipt is for, once, however many ask for it.</summary>
    public Task GiveBackAsync(Guid receipt) => redis.GetDatabase().ScriptEvaluateAsync(GiveBackReceipt, [KeyOf(receipt)]);

    private static RedisKey KeyOf(Guid receipt) => $"receipt:{receipt:N}";

    /// <summary>The counter that was in use at this time.</summary>
    public static string CounterOf(Quota quota, DateTimeOffset at) => $"{CountersOf(quota)}{at.UtcTicks / quota.Window.Ticks}";

    /// <summary>What the names of all its counters begin with.</summary>
    public static string CountersOf(Quota quota) => $"rate-limit:{quota.What}:";

    /// <param name="quota">What was counted.</param>
    /// <param name="now">When.</param>
    /// <param name="count">What the counter says with this one, or would say if there were room for it.</param>
    private static RateLimit LimitOf(Quota quota, DateTimeOffset now, long count)
    {
        var endsIn = TimeSpan.FromTicks(quota.Window.Ticks - (now.UtcTicks % quota.Window.Ticks));
        return new(CounterOf(quota, now), count <= quota.Most, quota.Most, Math.Max(0, quota.Most - count), endsIn, quota.Window, quota.Amount);
    }
}
