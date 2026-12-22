using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>An account of the current customer that can be used.</summary>
internal sealed record UsableAccount(Guid Id, Bank Bank, string Number, string Access, DateTimeOffset LinkedAt);

/// <summary>
/// Keeps the accounts that customers have linked. The number and the access of each are encrypted for exactly one customer,
/// bank and account. So nobody who can write to the database can give somebody else's account to themselves, or put their
/// own in somebody's place.
/// </summary>
internal sealed partial class LinkedAccounts(
    BanksDbContext database, CurrentCustomer customer, BankConnections banks, PersonalDataEncryption encryption, KeyedHash hash,
    TimeProvider time, ILogger<LinkedAccounts> logger)
{
    /// <summary>
    /// Links an account to the current customer, or renews the link if it is there already. Answers false if this person
    /// at the bank already has another Payzo account, or if this Payzo account belongs to somebody else at the bank.
    /// </summary>
    public async Task<bool> LinkAsync(LinkedAtBank linked, CancellationToken cancellationToken)
    {
        var person = hash.Of("bank-person-lookup", $"{linked.Bank.Id}/{linked.PersonReference}");
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        // Row-level security hides the rows of other customers, but the keys of the table still count them. So two people
        // who try at the same moment can't both get in, and whoever doesn't find their own row afterwards was second.
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.bank_customers (person_lookup, customer_id, bank) values ({person}, {customer.Id}, {linked.Bank.Id})
            on conflict do nothing
            """,
            cancellationToken);
        if (!await database.BankCustomers.AnyAsync(row => row.PersonLookup == person, cancellationToken))
        {
            return false;
        }

        var account = hash.Of("bank-account-lookup", $"{linked.Bank.Id}/{linked.AccountNumber}");
        var number = encryption.Encrypt(linked.AccountNumber, Place("account_number", linked.Bank.Id, account)).Value;
        var access = encryption.Encrypt(linked.Access, Place("access", linked.Bank.Id, account)).Value;
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.linked_accounts (id, customer_id, bank, account_lookup, account_number, access, linked_at)
            values ({Guid.CreateVersion7()}, {customer.Id}, {linked.Bank.Id}, {account}, {number}, {access}, {time.GetUtcNow()})
            on conflict (customer_id, account_lookup) do update set access = excluded.access, linked_at = excluded.linked_at
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>The current customer's accounts, the oldest first. One that doesn't really belong to them is left out.</summary>
    public async Task<IReadOnlyList<UsableAccount>> AllAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var accounts = await database.LinkedAccounts.AsNoTracking().OrderBy(account => account.Id).ToListAsync(cancellationToken);
        return [.. accounts.Select(account => TryOpen(account, out var usable) ? usable : null).OfType<UsableAccount>()];
    }

    private bool TryOpen(LinkedAccount account, [NotNullWhen(true)] out UsableAccount? usable)
    {
        usable = null;
        if (banks.Find(account.Bank) is not { Bank: var bank })
        {
            return false; // a bank that Payzo doesn't reach any more
        }

        try
        {
            usable = new(
                account.Id,
                bank,
                encryption.Decrypt(account.AccountNumber, Place("account_number", account.Bank, account.AccountLookup)),
                encryption.Decrypt(account.Access, Place("access", account.Bank, account.AccountLookup)),
                account.LinkedAt);
            return true;
        }
        catch (CryptographicException)
        {
            BelongsToSomebodyElse(account.Id, customer.Id);
            return false;
        }
    }

    private string Place(string column, string bank, string lookup) => $"banks.linked_accounts.{column}/{customer.Id}/{bank}/{lookup}";

    [LoggerMessage(LogLevel.Error, "The linked account {LinkId} was not linked by customer {CustomerId}, in whose name it is, so it isn't used. Somebody changed it in the database.")]
    private partial void BelongsToSomebodyElse(Guid linkId, Guid customerId);
}
