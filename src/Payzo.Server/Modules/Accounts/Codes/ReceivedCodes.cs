using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// The codes that went to a number, each for a day, as hashes. A stranger can use up what a number may get. But
/// all those messages are on the owner's phone, and whoever can name one of them gets another, whatever the limit
/// says. So nobody can keep an owner out. Naming one opens nothing by itself: it only sends a message to that phone.
/// </summary>
internal sealed class ReceivedCodes(IConnectionMultiplexer redis, Phones phones, KeyedHash hash)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    public Task AddAsync(PhoneNumber phone, string code) => redis.GetDatabase().StringSetAsync(KeyOf(phone, code), "sent", Lifetime);

    /// <summary>Whether this code went to this number. Each one counts once.</summary>
    public Task<bool> TakeAsync(PhoneNumber phone, string code) => redis.GetDatabase().KeyDeleteAsync(KeyOf(phone, code));

    private RedisKey KeyOf(PhoneNumber phone, string code) =>
        $"received-codes:{phones.Lookup(phone)}:{hash.Of("received-code", $"{phone.International}/{code}")}";
}
