using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// The codes that went to a number within the last day, as hashes. A stranger can use up what a number may get. But
/// all those messages are on the owner's phone, and whoever can name one of them gets another, whatever the limit
/// says. So nobody can keep an owner out. Naming one opens nothing by itself: it only sends a message to that phone.
/// </summary>
internal sealed class ReceivedCodes(IConnectionMultiplexer redis, Phones phones, KeyedHash hash)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    public async Task AddAsync(PhoneNumber phone, string code)
    {
        var transaction = redis.GetDatabase().CreateTransaction();
        _ = transaction.SetAddAsync(KeyOf(phone), HashOf(phone, code));
        _ = transaction.KeyExpireAsync(KeyOf(phone), Lifetime);
        await transaction.ExecuteAsync();
    }

    /// <summary>Whether this code went to this number. Each one counts once.</summary>
    public Task<bool> TakeAsync(PhoneNumber phone, string code) =>
        redis.GetDatabase().SetRemoveAsync(KeyOf(phone), HashOf(phone, code));

    private RedisKey KeyOf(PhoneNumber phone) => $"received-codes:{phones.Lookup(phone)}";

    private RedisValue HashOf(PhoneNumber phone, string code) => hash.Of("received-code", $"{phone.International}/{code}");
}
