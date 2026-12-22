using StackExchange.Redis;

namespace Payzo.Server.Operations;

/// <param name="Counter">Where it was counted.</param>
/// <param name="IsAllowed">Whether there was room for it.</param>
/// <param name="Most">How many there can be in one window.</param>
/// <param name="Left">How many more there can be in this window.</param>
/// <param name="EndsIn">How long until the next window, which starts from zero.</param>
/// <param name="Window">How long a window lasts.</param>
internal sealed record RateLimit(string Counter, bool IsAllowed, int Most, int Left, TimeSpan EndsIn, TimeSpan Window)
{
    /// <summary>
    /// Tells somebody who is signed in how much is left, in the headers of the draft standard for that
    /// (docs/agents/standards.md). Never use it before a phone number is proven.
    /// </summary>
    /// <param name="context">The request that was counted.</param>
    /// <param name="name">What the limit is about, such as <c>bank-links</c>.</param>
    public void TellSignedInPerson(HttpContext context, string name)
    {
        context.Response.Headers["RateLimit-Policy"] = $"\"{name}\";q={Most};w={(int)Window.TotalSeconds}";
        context.Response.Headers["RateLimit"] = $"\"{name}\";r={Left};t={(int)Math.Ceiling(EndsIn.TotalSeconds)}";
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
    /// <summary>
    /// Only while the counter is still there: a new one would never end. It is a script, because a transaction with a
    /// condition does nothing at all, and doesn't say so, when another copy of the server counts at the same moment.
    /// </summary>
    private const string GiveBack = "if redis.call('EXISTS', KEYS[1]) == 1 then redis.call('DECR', KEYS[1]) end";

    /// <param name="what">What is counted, and for whom. Never with personal data in it: use a keyed hash.</param>
    /// <param name="most">How many there can be in one window.</param>
    /// <param name="window">How long a window lasts.</param>
    public async Task<RateLimit> TakeAsync(string what, int most, TimeSpan window)
    {
        var now = time.GetUtcNow().Ticks;
        var counter = $"rate-limit:{what}:{now / window.Ticks}";
        var transaction = redis.GetDatabase().CreateTransaction();
        var counting = transaction.StringIncrementAsync(counter);
        _ = transaction.KeyExpireAsync(counter, window);
        await transaction.ExecuteAsync();

        var count = await counting;
        var limit = new RateLimit(counter, count <= most, most, (int)Math.Max(0, most - count), TimeSpan.FromTicks(window.Ticks - (now % window.Ticks)), window);
        if (!limit.IsAllowed)
        {
            await GiveBackAsync(limit);
        }

        return limit;
    }

    /// <summary>For something that was counted and then didn't happen.</summary>
    public Task GiveBackAsync(RateLimit limit) => redis.GetDatabase().ScriptEvaluateAsync(GiveBack, [limit.Counter]);
}
