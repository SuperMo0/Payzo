using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>Somebody who typed a phone number and isn't signed in yet.</summary>
/// <param name="Id">The hash of the secret in the person's cookie.</param>
/// <param name="Phone">The number they typed.</param>
/// <param name="IsProven">Whether they typed the right code, so the number is theirs.</param>
/// <param name="ResendAt">From when they can ask for another code.</param>
/// <param name="SessionId">The session this will open. It is known from the start, so asking twice opens one.</param>
/// <param name="Channel">How the last code was sent.</param>
/// <param name="ShownCode">Only in a demo: the code, for the page of whoever asked for it (<see cref="CodeSender.Screen"/>).</param>
internal sealed record SignInAttempt(
    string Id, PhoneNumber Phone, bool IsProven, DateTimeOffset ResendAt, Guid SessionId, CodeChannel Channel, string? ShownCode = null)
{
    /// <summary>Never the number or the code, so they can't end up in a log by accident.</summary>
    public override string ToString() => Id;
}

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
    IConnectionMultiplexer redis, CodeGuesses guesses, RateLimits limits, PersonalDataEncryption encryption, KeyedHash hash,
    IOptions<SignInOptions> options, TimeProvider time, SignInLog log)
{
    private static readonly CookieBuilder Cookie = HostCookies.Named("payzo-sign-in");
    private static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The fields with the receipts for what this sign-in used up for the number (<see cref="RateLimits.KeepReceiptAsync"/>):
    /// one for each code and for each wrong guess.
    /// </summary>
    private const string Receipt = "receipt/";

    /// <summary>How long somebody can take for one step.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How long a sign-in that succeeded can be repeated. If the answer got lost, the person taps again and needs no new code.
    /// </summary>
    private static readonly TimeSpan RepeatFor = TimeSpan.FromMinutes(1);

    // Each script runs as one step, also when many requests arrive at the same moment. A transaction with a condition
    // wouldn't do: when something else changes the sign-in meanwhile, it does nothing and doesn't say so.
    private const string TakeResend =
        """
        local resend_at = redis.call('HGET', KEYS[1], 'resend_at')
        if not resend_at or tonumber(resend_at) > tonumber(ARGV[1]) then return 0 end
        redis.call('HSET', KEYS[1], 'resend_at', ARGV[2])
        return 1
        """;

    private const string GiveResendBack = "if redis.call('EXISTS', KEYS[1]) == 1 then redis.call('HSET', KEYS[1], 'resend_at', ARGV[1]) end";

    private const string TakeTry =
        """
        local code, expires, group = unpack(redis.call('HMGET', KEYS[1], 'code', 'code_expires', 'group'))
        if not code or tonumber(expires) <= tonumber(ARGV[1]) then return false end
        local tries_left = redis.call('HINCRBY', KEYS[1], 'tries_left', -1)
        if tries_left < 0 then return false end
        return { code, tries_left, group, redis.call('HINCRBY', KEYS[1], 'tried', 1) }
        """;

    private const string UseCode =
        """
        if redis.call('HGET', KEYS[1], 'code') ~= ARGV[1] then return 0 end
        redis.call('HDEL', KEYS[1], 'code')
        redis.call('HSET', KEYS[1], 'proven', '1')
        redis.call('PEXPIRE', KEYS[1], ARGV[2])
        return 1
        """;

    private const string SaveCode =
        """
        if redis.call('HEXISTS', KEYS[1], 'proven') == 1 then return 0 end
        redis.call('HSET', KEYS[1], unpack(ARGV, 2))
        redis.call('PEXPIRE', KEYS[1], ARGV[1])
        return 1
        """;

    /// <summary>
    /// Notes the receipt of a wrong guess. Answers yes if the number has been proven meanwhile: then nobody comes for it.
    /// </summary>
    private const string KeepReceipt =
        """
        if redis.call('EXISTS', KEYS[1]) == 0 then return 0 end
        redis.call('HSET', KEYS[1], ARGV[1], 1)
        return redis.call('HEXISTS', KEYS[1], 'proven')
        """;

    private IDatabase Store => redis.GetDatabase();

    /// <summary>The sign-in this browser is in the middle of, if any.</summary>
    public async Task<SignInAttempt?> FindAsync(HttpRequest request)
    {
        if (Cookie.Read(request) is not { } secret)
        {
            return null;
        }

        var id = IdOf(secret);
        var fields = (await Store.HashGetAllAsync(KeyOf(id))).ToDictionary(field => field.Name.ToString(), field => field.Value);
        return fields.TryGetValue("phone", out var phone)
            ? new(
                id,
                new(encryption.Decrypt(new(phone.ToString()), PhonePlace(id))),
                fields.ContainsKey("proven"),
                DateTimeOffset.FromUnixTimeMilliseconds((long)fields["resend_at"]),
                Guid.Parse(fields["session"].ToString()),
                Enum.Parse<CodeChannel>(fields["channel"].ToString()),
                fields.TryGetValue("shown_code", out var shown) ? shown.ToString() : null)
            : null;
    }

    public bool IsTooEarlyForAnotherCode(SignInAttempt attempt) => attempt.ResendAt > time.GetUtcNow();

    /// <summary>Starts over in this browser, with a number and its first code.</summary>
    public async Task<SignInAttempt> StartAsync(HttpContext context, PhoneNumber phone, SentCode sent)
    {
        HashEntry[] receipts = [];
        if (await FindAsync(context.Request) is { } previous)
        {
            // Whoever types the same number again goes on: once they prove it, all of it was theirs.
            receipts = previous.Phone == phone ? await ReceiptsOfAsync(previous) : [];
            await Store.KeyDeleteAsync(KeyOf(previous.Id));
        }

        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var attempt = new SignInAttempt(IdOf(secret), phone, IsProven: false, ResendAt: default, Guid.CreateVersion7(), sent.Channel);
        attempt = await SaveCodeAsync(
            attempt,
            sent,
            [.. receipts,
            new("phone", encryption.Encrypt(phone.International, PhonePlace(attempt.Id)).Value),
            new("session", attempt.SessionId.ToString())]);
        // Longer than any step: Redis decides when it is over, and can say so.
        Cookie.Set(context, secret, TimeSpan.FromHours(1));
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
    public Task GiveResendBackAsync(SignInAttempt attempt) =>
        Store.ScriptEvaluateAsync(GiveResendBack, [KeyOf(attempt.Id)], [attempt.ResendAt.ToUnixTimeMilliseconds()]);

    /// <summary>
    /// Puts a new code in the place of the last one, unless that one arrived after all and the person has typed it meanwhile.
    /// </summary>
    public Task<SignInAttempt> ReplaceCodeAsync(SignInAttempt attempt, SentCode sent) => SaveCodeAsync(attempt, sent);

    /// <summary>
    /// Each call uses up one try, before anything is compared: of the five for this code, and of those for all codes of
    /// the group. A right code works for one caller, once. The last wrong try says at once that the code is of no use
    /// any more.
    /// </summary>
    public async Task<CodeCheck> CheckCodeAsync(SignInAttempt attempt, string code)
    {
        var taken = await Store.ScriptEvaluateAsync(
            TakeTry, [KeyOf(attempt.Id)], [time.GetUtcNow().ToUnixTimeMilliseconds()]);
        if (taken.IsNull)
        {
            return CodeCheck.Unusable;
        }

        var expected = taken[0].ToString();
        var isLast = (int)taken[1] == 0;
        var isFirst = (int)taken[3] == 1;
        // The first try always counts, also after strangers have used up all the tries they share. Otherwise they could spoil
        // the code that the owner is just typing. No other code is sent then, so that is one more guess for each code at most.
        var guess = await guesses.TakeAsync(taken[2].ToString());
        var isAllowed = guess.All(limit => limit.IsAllowed);
        if (!isAllowed && !isFirst)
        {
            log.CodeUsedUp();
            return CodeCheck.Unusable;
        }

        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(HashOf(attempt.Id, code))))
        {
            if (isAllowed)
            {
                var receipt = Guid.CreateVersion7();
                await limits.KeepReceiptAsync(receipt, guess);
                if ((bool)await Store.ScriptEvaluateAsync(KeepReceipt, [KeyOf(attempt.Id)], [Receipt + receipt.ToString("N")]))
                {
                    await limits.GiveBackAsync(receipt);
                }
            }

            if (isLast || !isAllowed)
            {
                log.CodeUsedUp();
                return CodeCheck.Unusable;
            }

            log.WrongCode();
            return CodeCheck.Wrong;
        }

        if (isAllowed)
        {
            await guesses.GiveBackAsync(guess);
        }

        var isUsed = (bool)await Store.ScriptEvaluateAsync(
            UseCode, [KeyOf(attempt.Id)], [expected, (long)Lifetime.TotalMilliseconds]);
        if (!isUsed)
        {
            return CodeCheck.Unusable;
        }

        await ForgetWhatWasCountedAsync(attempt);
        return CodeCheck.Right;
    }

    /// <summary>
    /// The number is this person's, so what they used up doesn't count for it any more. A stranger who asks for codes for
    /// this number afterwards gets as many as for any other, and can't tell that its owner was here.
    /// </summary>
    private async Task ForgetWhatWasCountedAsync(SignInAttempt attempt)
    {
        foreach (var field in await ReceiptsOfAsync(attempt))
        {
            await limits.GiveBackAsync(Guid.Parse(field.Name.ToString()[Receipt.Length..]));
        }
    }

    private async Task<HashEntry[]> ReceiptsOfAsync(SignInAttempt attempt) =>
        [.. (await Store.HashGetAllAsync(KeyOf(attempt.Id))).Where(field => field.Name.ToString().StartsWith(Receipt, StringComparison.Ordinal))];

    /// <summary>The person is signed in.</summary>
    public async Task FinishAsync(HttpContext context, SignInAttempt attempt)
    {
        // Only ever shorter: a repeated sign-in doesn't start the minute again, or the code would never be needed again.
        await Store.KeyExpireAsync(KeyOf(attempt.Id), RepeatFor, ExpireWhen.LessThanCurrentExpiry);
        Cookie.Delete(context);
    }

    /// <returns>The attempt as it is now. If its number has been proven meanwhile, the code is of no use any more.</returns>
    private async Task<SignInAttempt> SaveCodeAsync(SignInAttempt attempt, SentCode sent, params HashEntry[] fields)
    {
        var now = time.GetUtcNow();
        var resendAt = now + ResendAfter;
        var shown = options.Value.CodeSender == CodeSender.Screen ? sent.Code : null;
        HashEntry[] all =
        [
            .. fields,
            new("code", HashOf(attempt.Id, sent.Code)),
            new("group", sent.Group),
            new("channel", sent.Channel.ToString()),
            new("code_expires", (now + CodeLifetime).ToUnixTimeMilliseconds()),
            new("tries_left", sent.Tries),
            new("tried", 0),
            new("resend_at", resendAt.ToUnixTimeMilliseconds()),
            new(Receipt + sent.Id.ToString("N"), 1),
            .. shown is null ? (HashEntry[])[] : [new("shown_code", shown)],
        ];
        var isSaved = (bool)await Store.ScriptEvaluateAsync(
            SaveCode, [KeyOf(attempt.Id)], [(long)Lifetime.TotalMilliseconds, .. all.SelectMany(field => (RedisValue[])[field.Name, field.Value])]);
        if (!isSaved)
        {
            await limits.GiveBackAsync(sent.Id);
            return attempt with { IsProven = true };
        }

        return attempt with { ResendAt = resendAt, Channel = sent.Channel, ShownCode = shown };
    }

    private string HashOf(string id, string code) => hash.Of("sign-in-code", $"{id}/{code}");

    private static string IdOf(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static RedisKey KeyOf(string id) => $"sign-in:{id}";

    private static string PhonePlace(string id) => $"sign-in.phone/{id}";
}
