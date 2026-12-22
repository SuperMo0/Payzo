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

    public async Task<PersonInPhoneBook?> FindAsync(PhoneBookEntry number, CancellationToken cancellationToken) =>
        await customers.FindAsync(new PhoneNumber(number.Number), cancellationToken) is { Name: { } name } person ? new(person.Id, name) : null;
}
