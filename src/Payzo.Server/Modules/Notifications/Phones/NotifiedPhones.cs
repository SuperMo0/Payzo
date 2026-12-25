using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <summary>A phone that can be sent a notification now.</summary>
internal sealed record ReachablePhone(Guid Id, Subscription Subscription, string MadeFor)
{
    public override string ToString() => $"{Id}";
}

/// <summary>The phones of the current customer that get notifications.</summary>
internal sealed class NotifiedPhones(
    NotificationsDbContext database, CurrentCustomer customer, ISignedInPhones signedIn, PersonalDataEncryption encryption, KeyedHash hash, IServiceScopeFactory scopes,
    TimeProvider time, NotificationsLog log) : INotifiedPhones
{
    /// <summary>More than anybody uses. The newest stay, or somebody could make us send thousands of notifications for each payment.</summary>
    private const int Most = 10;

    /// <summary>Switches notifications on for a phone, or notes that its address or language has changed.</summary>
    public async Task AddAsync(Guid phone, Subscription subscription, string madeFor, string language, CancellationToken cancellationToken)
    {
        var address = HashOf(subscription);
        var locked = encryption.Encrypt(JsonSerializer.Serialize(subscription), Phone.SubscriptionPlace(phone, customer.Id)).Value;
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.phones (id, customer_id, address_hash, subscription, made_for, added_at) values ({phone}, {customer.Id}, {address}, {locked}, {madeFor}, {now})
            on conflict (id) do update set address_hash = excluded.address_hash, subscription = excluded.subscription, made_for = excluded.made_for;
            """,
            cancellationToken);
        // From now on it is the address of this phone, whoever had it before.
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.phone_addresses (address_hash, phone_id) values ({address}, {phone})
            on conflict (address_hash) do update set phone_id = excluded.phone_id
            """,
            cancellationToken);
        await database.PhoneAddresses.Where(one => one.PhoneId == phone && one.AddressHash != address).ExecuteDeleteAsync(cancellationToken);
        await DeleteAsync([.. await database.Phones.OrderByDescending(one => one.AddedAt).Skip(Most).Select(one => one.Id).ToListAsync(cancellationToken)], cancellationToken);
        await database.SetLanguageAsync(customer.Id, language, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Whether this phone gets notifications.</summary>
    public async Task<bool> HasAsync(Guid phone, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await OnesThatCount(database).AnyAsync(one => one.Id == phone, cancellationToken);
    }

    /// <summary>
    /// Those that can be sent something now. Phones on which the customer isn't signed in any more, and those whose address belongs to
    /// somebody else by now, are forgotten here.
    /// </summary>
    public async Task<IReadOnlyList<ReachablePhone>> FindAsync(CancellationToken cancellationToken)
    {
        var here = await signedIn.FindAsync(cancellationToken); // before the transaction, because it needs a connection of its own
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var all = await database.Phones.AsNoTracking().ToListAsync(cancellationToken);
        var counting = await OnesThatCount(database).Where(one => here.Contains(one.Id)).Select(one => one.Id).ToListAsync(cancellationToken);
        await DeleteAsync([.. all.Select(one => one.Id).Except(counting)], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return [.. all.Where(one => counting.Contains(one.Id)).Select(Open).OfType<ReachablePhone>()];
    }

    /// <summary>Of the current customer.</summary>
    public async Task ForgetAsync(Guid phone, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await DeleteAsync([phone], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ForgetAsync(Guid owner, Guid phone, CancellationToken cancellationToken)
    {
        await using var theirs = scopes.CreateScopeFor(owner);
        await theirs.ServiceProvider.GetRequiredService<NotifiedPhones>().ForgetAsync(phone, cancellationToken);
    }

    private static IQueryable<Phone> OnesThatCount(NotificationsDbContext database) =>
        database.Phones.Where(phone => database.PhoneAddresses.Any(address => address.AddressHash == phone.AddressHash && address.PhoneId == phone.Id));

    private async Task DeleteAsync(Guid[] phones, CancellationToken cancellationToken)
    {
        if (phones is [])
        {
            return;
        }

        // Only those that are the customer's own: anybody could name the id of another phone.
        var own = await database.Phones.Where(phone => phones.Contains(phone.Id)).Select(phone => phone.Id).ToListAsync(cancellationToken);
        await database.PhoneAddresses.Where(address => own.Contains(address.PhoneId)).ExecuteDeleteAsync(cancellationToken);
        await database.Phones.Where(phone => own.Contains(phone.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    private ReachablePhone? Open(Phone phone)
    {
        try
        {
            var subscription = encryption.Decrypt(phone.Subscription, Phone.SubscriptionPlace(phone.Id, phone.CustomerId));
            return new(phone.Id, JsonSerializer.Deserialize<Subscription>(subscription)!, phone.MadeFor);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            log.PhoneNotReadable(phone.Id); // somebody has moved or changed it in the database
            return null;
        }
    }

    private string HashOf(Subscription subscription) => hash.Of("push-address", subscription.Endpoint);
}
