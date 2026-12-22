using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.SignIn;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// How often a code may be sent. The limit counts per phone number, whether it has an account or not, so nobody
/// can flood a phone with messages or guess at one code after another.
/// </summary>
internal sealed class CodeLimits(IConnectionMultiplexer redis, IOptions<SignInOptions> options, TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    // The times at which this number got a code. Checking and counting is one step, also for parallel requests.
    private const string Take =
        """
        local now, window, most = tonumber(ARGV[1]), tonumber(ARGV[2]), tonumber(ARGV[3])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - window)
        if redis.call('ZCARD', KEYS[1]) >= most then
          return tonumber(redis.call('ZRANGE', KEYS[1], 0, 0, 'WITHSCORES')[2]) + window - now
        end
        redis.call('ZADD', KEYS[1], now, ARGV[4])
        redis.call('PEXPIRE', KEYS[1], window)
        return 0
        """;

    /// <summary>Counts one code. Answers how long to wait instead, if there were too many.</summary>
    public async Task<TimeSpan?> TakeAsync(byte[] phoneLookup)
    {
        var wait = (long)await redis.GetDatabase().ScriptEvaluateAsync(
            Take,
            [$"codes-sent:{Convert.ToHexString(phoneLookup)}"],
            [time.GetUtcNow().ToUnixTimeMilliseconds(), (long)Window.TotalMilliseconds, options.Value.CodesPerHour, Guid.NewGuid().ToString()]);
        return wait > 0 ? TimeSpan.FromMilliseconds(wait) : null;
    }
}
