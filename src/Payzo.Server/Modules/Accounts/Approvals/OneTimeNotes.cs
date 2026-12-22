using System.Security.Cryptography;
using System.Text.Json;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <summary>
/// Keeps something from one request of a phone for a later one, in Redis: the challenge for a passkey, or an approval.
/// Each note works once, within five minutes, and only until the customer chooses another PIN. It is encrypted for its
/// place, so whoever can write to Redis can't make one up.
/// </summary>
internal sealed class OneTimeNotes(
    IConnectionMultiplexer redis, PersonalDataEncryption encryption, CustomerDirectory customers, CurrentCustomer customer, TimeProvider time)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private IDatabase Store => redis.GetDatabase();

    /// <summary>Takes the place of an earlier note with this name.</summary>
    /// <param name="securityStamp">
    /// From before anything was checked. If the PIN changes while a request is on its way, its note is over too.
    /// </param>
    public async Task KeepAsync(string name, string text, string securityStamp)
    {
        var note = new Note(text, securityStamp, time.GetUtcNow() + Lifetime);
        await Store.StringSetAsync(KeyOf(name), encryption.Encrypt(JsonSerializer.Serialize(note), KeyOf(name)).Value, Lifetime);
    }

    /// <summary>Reads a note and leaves it there.</summary>
    public async Task<Note?> LookAsync(string name) => await ReadAsync(name, await Store.StringGetAsync(KeyOf(name)));

    /// <summary>Reads a note and throws it away, in one step. Of two requests at the same moment, only one gets it.</summary>
    public async Task<Note?> TakeAsync(string name) => await ReadAsync(name, await Store.StringGetDeleteAsync(KeyOf(name)));

    private async Task<Note?> ReadAsync(string name, RedisValue kept)
    {
        if (kept.IsNull)
        {
            return null;
        }

        try
        {
            var note = JsonSerializer.Deserialize<Note>(encryption.Decrypt(new(kept.ToString()), KeyOf(name)))!;
            return note.Expires > time.GetUtcNow() && note.SecurityStamp == await customers.GetSecurityStampAsync(customer.Id) ? note : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static string KeyOf(string name) => $"one-time:{name}";
}

/// <param name="Text">What was kept.</param>
/// <param name="SecurityStamp">Identity's, which every new PIN changes.</param>
/// <param name="Expires">When it is too old.</param>
internal sealed record Note(string Text, string SecurityStamp, DateTimeOffset Expires);
