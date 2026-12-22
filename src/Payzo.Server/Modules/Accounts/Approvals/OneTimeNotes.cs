using System.Globalization;
using System.Security.Cryptography;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <summary>
/// Keeps something from one request of a phone for a later one, in Redis: the challenge for a passkey, or an approval.
/// Each note works once, within five minutes, and only for the same session. It is encrypted for its place, so whoever
/// can write to Redis can't make one up.
/// </summary>
internal sealed class OneTimeNotes(IConnectionMultiplexer redis, PersonalDataEncryption encryption, TimeProvider time)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>Takes the place of an earlier note with this name.</summary>
    public async Task KeepAsync(Guid session, string name, string text)
    {
        var key = KeyOf(session, name);
        var expires = (time.GetUtcNow() + Lifetime).ToUnixTimeMilliseconds();
        await redis.GetDatabase().StringSetAsync(key, encryption.Encrypt($"{expires} {text}", key).Value, Lifetime);
    }

    /// <summary>Reads a note and throws it away, in one step. Answers null if there is none, or if it is too old.</summary>
    public async Task<string?> TakeAsync(Guid session, string name)
    {
        var key = KeyOf(session, name);
        var kept = await redis.GetDatabase().StringGetAsync(key);
        if (kept.IsNull)
        {
            return null;
        }

        try
        {
            var parts = encryption.Decrypt(new(kept.ToString()), key).Split(' ', 2);
            var expires = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(parts[0], CultureInfo.InvariantCulture));
            return expires > DateTimeOffset.MinValue ? parts[1] : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static string KeyOf(Guid session, string name) => $"one-time:{session}:{name}";
}
