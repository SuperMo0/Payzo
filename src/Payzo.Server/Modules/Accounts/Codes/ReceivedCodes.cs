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

    /// <param name="phone">Where it went.</param>
    /// <param name="code">Six digits.</param>
    /// <param name="message">The message that it is in, by which <see cref="ForgetAsync"/> finds it.</param>
    public async Task AddAsync(PhoneNumber phone, string code, Guid message)
    {
        await redis.GetDatabase().StringSetAsync(KeyOf(message), (string?)KeyOf(phone, code), Lifetime);
        await PutBackAsync(phone, code);
    }

    /// <summary>For one that was taken and brought nothing.</summary>
    public Task PutBackAsync(PhoneNumber phone, string code) => redis.GetDatabase().StringSetAsync(KeyOf(phone, code), "sent", Lifetime);

    /// <summary>Whether this code went to this number. Each one counts once.</summary>
    public Task<bool> TakeAsync(PhoneNumber phone, string code) => redis.GetDatabase().KeyDeleteAsync(KeyOf(phone, code));

    /// <summary>
    /// The message never arrived, so nobody can know its code. While a phone is off, a stranger can ask for hundreds of
    /// codes, and one of so many would soon be guessed.
    /// </summary>
    public async Task ForgetAsync(Guid message)
    {
        if (await redis.GetDatabase().StringGetDeleteAsync(KeyOf(message)) is { IsNull: false } code)
        {
            await redis.GetDatabase().KeyDeleteAsync((string?)code);
        }
    }

    private static RedisKey KeyOf(Guid message) => $"received-codes:message:{message:N}";

    private RedisKey KeyOf(PhoneNumber phone, string code) =>
        $"received-codes:{phones.Lookup(phone)}:{hash.Of("received-code", $"{phone.International}/{code}")}";
}
