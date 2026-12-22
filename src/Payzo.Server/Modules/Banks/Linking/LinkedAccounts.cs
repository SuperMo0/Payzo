using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>An account of the current customer that can be used.</summary>
/// <param name="Receives">Whether money for the customer arrives here. Of all their accounts, exactly one does.</param>
internal sealed record UsableAccount(Guid Id, Bank Bank, string Number, string Access, DateTimeOffset LinkedAt, bool Receives);

internal enum LinkOutcome
{
    Linked,

    /// <summary>This person at the bank already has another Payzo account.</summary>
    PersonHasAnotherAccount,

    /// <summary>This Payzo account already belongs to somebody else at the bank.</summary>
    AccountHasAnotherPerson,
}

/// <param name="OldAccess">What the account was used with until now, if it was linked before. Nobody needs it any more.</param>
internal sealed record LinkResult(LinkOutcome Outcome, string? OldAccess = null);

internal enum RemoveOutcome
{
    Removed,

    /// <summary>The customer has no such account, or not the one where money should arrive instead.</summary>
    UnknownAccount,

    /// <summary>Money arrives in this account, and the customer has others. They have to say which one takes its place.</summary>
    ChooseReceivingAccount,
}

/// <param name="Unused">The permission for the account, which now goes back to the bank.</param>
internal sealed record RemoveResult(RemoveOutcome Outcome, UnusedPermission? Unused = null);

/// <summary>
/// Keeps the accounts that customers have linked. The number and the access of each are encrypted for exactly one customer,
/// bank and account. So nobody who can write to the database can give somebody else's account to themselves, or put their
/// own in somebody's place.
/// </summary>
internal sealed partial class LinkedAccounts(
    BanksDbContext database, CurrentCustomer customer, BankConnections banks, PersonalDataEncryption encryption, KeyedHash hash,
    UnusedPermissions permissions, TimeProvider time, ILogger<LinkedAccounts> logger)
{
    /// <summary>
    /// Links an account to the current customer, or renews the link if it is there already. In the first one of a customer,
    /// money arrives from then on: the database itself sees to that.
    /// </summary>
    public async Task<LinkResult> LinkAsync(LinkedAtBank linked, CancellationToken cancellationToken)
    {
        var person = hash.Of("bank-person-lookup", $"{linked.Bank.Id}/{linked.PersonReference}");
        await using var transaction = await BeginChangeAsync(cancellationToken);

        // Row-level security hides the rows of other customers, but the keys of the table still count them. So two people
        // who try at the same moment can't both get in. Afterwards, the customer finds their own row with this person, or
        // with somebody else, or none, because the person is with another customer.
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.bank_customers (person_lookup, customer_id, bank) values ({person}, {customer.Id}, {linked.Bank.Id})
            on conflict do nothing
            """,
            cancellationToken);
        var mine = await database.BankCustomers.AsNoTracking().SingleOrDefaultAsync(row => row.Bank == linked.Bank.Id, cancellationToken);
        if (mine?.PersonLookup != person)
        {
            return new(mine is null ? LinkOutcome.PersonHasAnotherAccount : LinkOutcome.AccountHasAnotherPerson);
        }

        var account = hash.Of("bank-account-lookup", $"{linked.Bank.Id}/{linked.AccountNumber}");
        var before = await database.LinkedAccounts
            .FromSql($"select * from banks.linked_accounts where account_lookup = {account} for update")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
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
        return new(LinkOutcome.Linked, before is not null && TryOpen(before, receives: false, out var usable) ? usable.Access : null);
    }

    /// <summary>The current customer's accounts, the oldest first. One that doesn't really belong to them is left out.</summary>
    public async Task<IReadOnlyList<UsableAccount>> AllAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await ReadAsync(cancellationToken);
    }

    /// <summary>Lets money arrive in this account from now on, and in no other.</summary>
    /// <returns>False if the customer has no such account.</returns>
    public async Task<bool> ReceiveAtAsync(Approval approval, Guid account, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.ReceiveAt(account));

        await using var transaction = await BeginChangeAsync(cancellationToken);
        if (!(await ReadAsync(cancellationToken)).Any(one => one.Id == account))
        {
            return false;
        }

        await SetReceivingAsync(account, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        ReceivesAt(customer.Id, account);
        return true;
    }

    /// <summary>
    /// Forgets an account: its number, and what Payzo used it with. The permission at the bank still has to be given back
    /// afterwards, with <see cref="UnusedPermissions.GiveBackAsync"/>. A payment of the past has its own copy of what its
    /// history shows, and needs nothing from here.
    /// </summary>
    /// <param name="receiveAt">Where money arrives from then on. Only whoever removes the account where it arrives now has to say it.</param>
    public async Task<RemoveResult> RemoveAsync(Approval approval, Guid account, Guid? receiveAt, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.RemoveAccount(account, receiveAt));

        await using var transaction = await BeginChangeAsync(cancellationToken);
        var all = await ReadAsync(cancellationToken);
        var others = all.Where(one => one.Id != account).ToList();
        if (all.SingleOrDefault(one => one.Id == account) is not { } removed || (receiveAt is not null && !others.Any(one => one.Id == receiveAt)))
        {
            return new(RemoveOutcome.UnknownAccount);
        }

        if (removed.Receives && receiveAt is null && others.Count > 0)
        {
            return new(RemoveOutcome.ChooseReceivingAccount);
        }

        // #34 fills this place. A payment from this account that is sending or checking holds up the removal: Payzo may still
        // have to send its instruction, and for that it needs the permission. One to this account doesn't, and neither does one
        // that is settled, because asking a bank how a payment stands doesn't need the person's permission. Whoever starts a
        // payment has to wait for the same turn (BeginChangeAsync), so that none begins after this question.

        if (receiveAt is not null)
        {
            await SetReceivingAsync(receiveAt.Value, cancellationToken);
        }
        else if (removed.Receives)
        {
            await LeaveReceivingAsync(account, cancellationToken);
        }

        await database.LinkedAccounts.Where(one => one.Id == account).ExecuteDeleteAsync(cancellationToken);
        var unused = permissions.Add(removed.Bank.Id, removed.Access);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        Removed(customer.Id, account, removed.Bank.Id);
        return new(RemoveOutcome.Removed, unused);
    }

    /// <summary>
    /// Whatever changes the accounts of one customer waits here for its turn, on all copies of the server. The database
    /// refuses two receiving accounts or none anyway, but then one of two requests at the same moment would get an error.
    /// </summary>
    private async Task<IDbContextTransaction> BeginChangeAsync(CancellationToken cancellationToken)
    {
        var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"select pg_advisory_xact_lock(hashtextextended({$"banks.linked_accounts/{customer.Id}"}, 0))", cancellationToken);
        return transaction;
    }

    private async Task<IReadOnlyList<UsableAccount>> ReadAsync(CancellationToken cancellationToken)
    {
        var accounts = await (
            from account in database.LinkedAccounts
            join receiving in database.ReceivingAccounts on account.CustomerId equals receiving.CustomerId
            orderby account.Id
            select new { Account = account, Receives = receiving.AccountId == account.Id }).AsNoTracking().ToListAsync(cancellationToken);
        return [.. accounts.Select(one => TryOpen(one.Account, one.Receives, out var usable) ? usable : null).OfType<UsableAccount>()];
    }

    private Task<int> SetReceivingAsync(Guid account, CancellationToken cancellationToken) =>
        database.ReceivingAccounts.Where(mine => mine.CustomerId == customer.Id)
            .ExecuteUpdateAsync(mine => mine.SetProperty(one => one.AccountId, account), cancellationToken);

    /// <summary>
    /// For the last account that the person sees. There can still be one that Payzo can't use any more, such as one at a bank
    /// that it doesn't reach now. The database wants one of them to have this place, so it is that one.
    /// </summary>
    private async Task LeaveReceivingAsync(Guid account, CancellationToken cancellationToken)
    {
        var hidden = await database.LinkedAccounts.Where(one => one.Id != account).Select(one => (Guid?)one.Id).FirstOrDefaultAsync(cancellationToken);
        if (hidden is not null)
        {
            await SetReceivingAsync(hidden.Value, cancellationToken);
            return;
        }

        await database.ReceivingAccounts.Where(mine => mine.CustomerId == customer.Id).ExecuteDeleteAsync(cancellationToken);
    }

    private bool TryOpen(LinkedAccount account, bool receives, [NotNullWhen(true)] out UsableAccount? usable)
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
                account.LinkedAt,
                receives);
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

    [LoggerMessage(LogLevel.Information, "Money for customer {CustomerId} arrives in the linked account {LinkId} from now on")]
    private partial void ReceivesAt(Guid customerId, Guid linkId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} removed the linked account {LinkId} at {Bank}")]
    private partial void Removed(Guid customerId, Guid linkId, string bank);
}
