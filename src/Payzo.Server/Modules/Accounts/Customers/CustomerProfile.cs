using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

internal sealed class CustomerProfile(
    AccountsDbContext database, CustomerDirectory customers, CurrentCustomer customer, PersonalDataEncryption encryption) : ICustomerProfile
{
    public async Task<string> PhoneNumberAsync(CancellationToken cancellationToken) =>
        (await customers.GetPhoneAsync(customer.Id, cancellationToken)).International;

    public async Task<string?> NameAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Customers.Where(me => me.Id == customer.Id).Select(me => me.Name).SingleAsync(cancellationToken) is { } name
            ? encryption.Decrypt(name, Customer.NamePlace(customer.Id))
            : null;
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
