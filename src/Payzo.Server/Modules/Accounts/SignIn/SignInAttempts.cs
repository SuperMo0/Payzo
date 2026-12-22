using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>Somebody who typed a phone number and isn't signed in yet.</summary>
/// <param name="Id">The hash of the secret in the person's cookie.</param>
/// <param name="Phone">The number they typed.</param>
/// <param name="IsProven">Whether they typed the right code, so the number is theirs.</param>
/// <param name="ResendAt">From when they can ask for another code.</param>
/// <param name="SessionId">The session this will open. It is known from the start, so asking twice opens one.</param>
internal sealed record SignInAttempt(string Id, PhoneNumber Phone, bool IsProven, DateTimeOffset ResendAt, Guid SessionId);

internal enum CodeCheck
{
    Right,
    Wrong,

    /// <summary>It is too old, was used, was guessed at too often, or a newer one took its place.</summary>
    Unusable,
}

/// <summary>
/// The sign-ins that are under way, in Redis, where they expire. Each belongs to one browser, which holds its
/// secret in a cookie, and so does the code: a stranger who types the same number gets a code and tries of
/// their own, and can neither use up the owner's nor replace them.
/// </summary>
internal sealed class SignInAttempts(
    IConnectionMultiplexer redis, PersonalDataEncryption encryption, IOptions<Keys> keys, TimeProvider time, SignInLog log)
{
    public const string Cookie = "__Host-payzo-sign-in";
    private static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(30);

    private const int CodeTries = 5;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>How long somebody can take for one step.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long a sign-in that succeeded can be repeated. If the answer got lost, the person taps again and needs no new code.
    /// </summary>
    private static readonly TimeSpan RepeatFor = TimeSpan.FromMinutes(1);

    // Each script runs as one step, also when many requests arrive at the same moment.
    private const string TakeResend =
        """
        local resend_at = redis.call('HGET', KEYS[1], 'resend_at')
        if not resend_at or tonumber(resend_at) > tonumber(ARGV[1]) then return 0 end
        redis.call('HSET', KEYS[1], 'resend_at', ARGV[2])
        return 1
        """;

    private const string TakeTry =
        """
        local code, expires = unpack(redis.call('HMGET', KEYS[1], 'code', 'code_expires'))
        if not code or tonumber(expires) <= tonumber(ARGV[1]) then return false end
        local tries_left = redis.call('HINCRBY', KEYS[1], 'tries_left', -1)
        if tries_left < 0 then return false end
        return { code, tries_left }
        """;

    private const string UseCode =
        """
        if redis.call('HGET', KEYS[1], 'code') ~= ARGV[1] then return 0 end
        redis.call('HDEL', KEYS[1], 'code')
        redis.call('HSET', KEYS[1], 'proven', '1')
        redis.call('PEXPIRE', KEYS[1], ARGV[2])
        return 1
        """;

    private readonly byte[] _codeKey = Convert.FromBase64String(keys.Value.Codes);

    private IDatabase Store => redis.GetDatabase();

    /// <summary>The sign-in this browser is in the middle of, if any.</summary>
    public async Task<SignInAttempt?> FindAsync(HttpRequest request)
    {
        if (request.Cookies[Cookie] is not { Length: > 0 } secret)
        {
            return null;
        }

        var id = IdOf(secret);
        var fields = (await Store.HashGetAllAsync(KeyOf(id))).ToDictionary(field => field.Name.ToString(), field => field.Value);
        return fields.TryGetValue("phone", out var phone)
            ? new(
                id,
                new(encryption.Decrypt(new((byte[])phone!), PhonePlace(id))),
                fields.ContainsKey("proven"),
                DateTimeOffset.FromUnixTimeMilliseconds((long)fields["resend_at"]),
                Guid.Parse(fields["session"].ToString()))
            : null;
    }

    public bool IsTooEarlyForAnotherCode(SignInAttempt attempt) => attempt.ResendAt > time.GetUtcNow();

    /// <summary>Starts over in this browser, with a number and its first code.</summary>
    public async Task<SignInAttempt> StartAsync(HttpContext context, PhoneNumber phone, string code)
    {
        if (await FindAsync(context.Request) is { } previous)
        {
            await Store.KeyDeleteAsync(KeyOf(previous.Id));
        }

        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var attempt = new SignInAttempt(IdOf(secret), phone, IsProven: false, ResendAt: default, Guid.CreateVersion7());
        attempt = await SaveCodeAsync(
            attempt,
            code,
            new("phone", encryption.Encrypt(phone.International, PhonePlace(attempt.Id)).Bytes),
            new("session", attempt.SessionId.ToString()));
        // Longer than any step: Redis decides when it is over, and can say so.
        HostCookies.Set(context.Response, Cookie, secret, TimeSpan.FromHours(1));
        return attempt;
    }

    /// <summary>Whether another code may be sent now. Of two requests at the same moment, only one hears yes.</summary>
    public async Task<bool> TakeResendAsync(SignInAttempt attempt)
    {
        var now = time.GetUtcNow();
        return (bool)await Store.ScriptEvaluateAsync(
            TakeResend,
            [KeyOf(attempt.Id)],
            [now.ToUnixTimeMilliseconds(), (now + ResendAfter).ToUnixTimeMilliseconds()]);
    }

    /// <summary>No code was sent after all, so the person can ask again at once.</summary>
    public async Task GiveResendBackAsync(SignInAttempt attempt)
    {
        var transaction = Store.CreateTransaction();
        transaction.AddCondition(Condition.KeyExists(KeyOf(attempt.Id)));
        _ = transaction.HashSetAsync(KeyOf(attempt.Id), "resend_at", attempt.ResendAt.ToUnixTimeMilliseconds());
        await transaction.ExecuteAsync();
    }

    /// <summary>Puts a new code in the place of the last one.</summary>
    public Task<SignInAttempt> ReplaceCodeAsync(SignInAttempt attempt, string code) => SaveCodeAsync(attempt, code);

    /// <summary>
    /// Each call uses up one try, before anything is compared. A right code works for one caller, once. The last
    /// wrong try says at once that the code is of no use any more.
    /// </summary>
    public async Task<CodeCheck> CheckCodeAsync(SignInAttempt attempt, string code)
    {
        var taken = await Store.ScriptEvaluateAsync(
            TakeTry, [KeyOf(attempt.Id)], [time.GetUtcNow().ToUnixTimeMilliseconds()]);
        if (taken.IsNull)
        {
            return CodeCheck.Unusable;
        }

        var expected = (byte[])taken[0]!;
        if (!CryptographicOperations.FixedTimeEquals(expected, HashOf(attempt.Id, code)))
        {
            if ((int)taken[1] == 0)
            {
                log.CodeUsedUp();
                return CodeCheck.Unusable;
            }

            log.WrongCode();
            return CodeCheck.Wrong;
        }

        var isUsed = (bool)await Store.ScriptEvaluateAsync(
            UseCode, [KeyOf(attempt.Id)], [expected, (long)Lifetime.TotalMilliseconds]);
        return isUsed ? CodeCheck.Right : CodeCheck.Unusable;
    }

    /// <summary>The person is signed in.</summary>
    public async Task FinishAsync(HttpContext context, SignInAttempt attempt)
    {
        await Store.KeyExpireAsync(KeyOf(attempt.Id), RepeatFor);
        HostCookies.Delete(context.Response, Cookie);
    }

    private async Task<SignInAttempt> SaveCodeAsync(SignInAttempt attempt, string code, params HashEntry[] fields)
    {
        var now = time.GetUtcNow();
        var resendAt = now + ResendAfter;
        var transaction = Store.CreateTransaction();
        _ = transaction.HashSetAsync(
            KeyOf(attempt.Id),
            [
                .. fields,
                new("code", HashOf(attempt.Id, code)),
                new("code_expires", (now + CodeLifetime).ToUnixTimeMilliseconds()),
                new("tries_left", CodeTries),
                new("resend_at", resendAt.ToUnixTimeMilliseconds()),
            ]);
        _ = transaction.KeyExpireAsync(KeyOf(attempt.Id), Lifetime);
        await transaction.ExecuteAsync();
        return attempt with { ResendAt = resendAt };
    }

    /// <summary>A code is only six digits, so its hash needs a key: without one, all million could be tried.</summary>
    private byte[] HashOf(string id, string code) => HMACSHA256.HashData(_codeKey, Encoding.UTF8.GetBytes($"{id}/{code}"));

    private static string IdOf(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static RedisKey KeyOf(string id) => $"sign-in:{id}";

    private static string PhonePlace(string id) => $"sign-in.phone/{id}";
}
