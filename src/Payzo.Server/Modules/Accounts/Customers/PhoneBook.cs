using System.Diagnostics.CodeAnalysis;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Accounts.Customers;

internal sealed class PhoneBook(Phones phones, CustomerDirectory customers) : IPhoneBook
{
    public bool TryRead(string typed, [NotNullWhen(true)] out PhoneBookEntry? number)
    {
        number = phones.TryRead(typed, out var phone) ? new(phone.International, phones.Lookup(phone)) : null;
        return number is not null;
    }

    public Task<Guid?> FindAsync(PhoneBookEntry number, CancellationToken cancellationToken) =>
        customers.FindIdAsync(new PhoneNumber(number.Number), cancellationToken);
}
