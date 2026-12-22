using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

internal sealed class CustomerProfile(AccountsDbContext database, CurrentCustomer customer, PersonalDataEncryption encryption) : ICustomerProfile
{
    public async Task<string> PhoneNumberAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var phone = await database.Customers.Select(me => me.Phone).SingleAsync(cancellationToken);
        return encryption.Decrypt(phone, Customer.PhonePlace(customer.Id));
    }

    public async Task SetNameFromBankAsync(string name, CancellationToken cancellationToken)
    {
        EncryptedText? encrypted = encryption.Encrypt(name, Customer.NamePlace(customer.Id));
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Customers.Where(me => me.Name == null)
            .ExecuteUpdateAsync(me => me.SetProperty(one => one.Name, encrypted), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
