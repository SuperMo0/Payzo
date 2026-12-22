using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>Finds customers.</summary>
internal sealed class CustomerDirectory(AccountsDbContext database, Phones phones)
{
    /// <summary>
    /// Holds the lookup of one phone number until the end of the transaction. The database then also shows
    /// the row with exactly that number, for reading only.
    /// </summary>
    public const string PhoneLookupSetting = "payzo.phone_lookup";

    /// <summary>
    /// The only way to a customer before anybody is signed in. Call it only for somebody who proved with a
    /// code that the number is theirs: the answer says whether it has an account.
    /// </summary>
    public async Task<Guid?> FindIdAsync(PhoneNumber phone, CancellationToken cancellationToken)
    {
        var lookup = phones.Lookup(phone);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"select set_config({PhoneLookupSetting}, {Convert.ToHexString(lookup)}, true)", cancellationToken);
        return await database.Customers
            .Where(customer => customer.PhoneLookup == lookup)
            .Select(customer => (Guid?)customer.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>The current customer's own row. Others who want to change it wait until the transaction ends.</summary>
    public Task<Customer> LockAsync(Guid id, CancellationToken cancellationToken) =>
        database.Customers
            .FromSql($"select * from accounts.customers where id = {id} for update")
            .SingleAsync(cancellationToken);
}
