using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Admin.Contracts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>An account of the current customer that can be used.</summary>
/// <param name="Name">The full name of its owner, as this bank has it. Others see the name of the account that they pay.</param>
/// <param name="IsChosen">Whether this is the one of all their accounts where money for the customer should arrive. At most one is.</param>
/// <param name="CanReceive">
/// Whether money can arrive here at all. It can't at a bank whose connection isn't fit for payments
/// (<see cref="IBankConnection.IsFitForPayments"/>).
/// </param>
internal sealed record UsableAccount(Guid Id, Bank Bank, string Number, string Name, string Access, DateTimeOffset LinkedAt, bool IsChosen, bool CanReceive)
{
    /// <summary>
    /// Whether money for the customer arrives here now. If the one that is chosen can't get any, or can't be used any more, none of them does
    /// until the customer chooses or links another.
    /// </summary>
    public bool Receives => IsChosen && CanReceive;

    /// <summary>Never what is in it, so that can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} at {Bank.Id}";
}

internal enum LinkOutcome
{
    Linked,

    /// <summary>This person at the bank already has another Payzo account.</summary>
    PersonHasAnotherAccount,

    /// <summary>This Payzo account already belongs to somebody else at the bank.</summary>
    AccountHasAnotherPerson,

    /// <summary>It has taken so long that Payzo has begun to give the permission back.</summary>
    TooLate,
}

/// <param name="Unused">The permission that the account was used with until now, if it was linked before. It goes back to the bank.</param>
internal sealed record LinkResult(LinkOutcome Outcome, UnusedPermission? Unused = null);

internal enum ReceiveOutcome
{
    Receives,

    /// <summary>The customer has no such account.</summary>
    UnknownAccount,

    /// <summary>Payzo sends no money to this bank.</summary>
    CannotReceive,
}

internal enum RemoveOutcome
{
    Removed,

    /// <summary>The customer has no such account, or not the one where money should arrive instead.</summary>
    UnknownAccount,

    /// <summary>The one where money should arrive instead can't get any.</summary>
    CannotReceive,

    /// <summary>Money should arrive in this account, and the customer has others that can get it. They have to say which one takes its place.</summary>
    ChooseReceivingAccount,

    /// <summary>A payment from this account is still on its way.</summary>
    PaymentUnderway,
}

/// <param name="Unused">The permission for the account, which now goes back to the bank.</param>
internal sealed record RemoveResult(RemoveOutcome Outcome, UnusedPermission? Unused = null);

/// <summary>
/// Keeps the accounts that customers have linked. The number, the name and the access of each are encrypted for exactly one
/// customer, bank and account. So nobody who can write to the database can give somebody else's account to themselves, or put
/// their own in somebody's place, or let one account show the name of another.
/// </summary>
internal sealed partial class LinkedAccounts(
    BanksDbContext database, CurrentCustomer customer, BankConnections banks, PersonalDataEncryption encryption, KeyedHash hash,
    UnusedPermissions permissions, IPaymentsUnderway payments, IAuditLog audit, TimeProvider time, ILogger<LinkedAccounts> logger)
{
    /// <summary>
    /// Links an account to the current customer, or renews the link if it is there already. If money arrives in none of the
    /// accounts that they can use, it arrives in this one from then on. If this one can't get any, what they chose before stays.
    /// </summary>
    /// <param name="given">The permission that came with it, from where <see cref="UnusedPermissions.KeepAsync"/> has kept it. If the account isn't linked, it is still there.</param>
    public async Task<LinkResult> LinkAsync(LinkedAtBank linked, UnusedPermission given, CancellationToken cancellationToken)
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

        if (!await permissions.TakeOutAsync(given, cancellationToken))
        {
            return new(LinkOutcome.TooLate);
        }

        var receivesSomewhere = (await ReadAsync(cancellationToken)).Any(one => one.Receives);
        var account = hash.Of("bank-account-lookup", $"{linked.Bank.Id}/{linked.AccountNumber}");
        var before = await database.LinkedAccounts
            .FromSql($"select * from banks.linked_accounts where account_lookup = {account} for update")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var id = before?.Id ?? Guid.CreateVersion7();
        var number = encryption.Encrypt(linked.AccountNumber, Place("account_number", linked.Bank.Id, account)).Value;
        var name = encryption.Encrypt(linked.Name, Place("name", linked.Bank.Id, account)).Value;
        var access = encryption.Encrypt(linked.Access, Place("access", linked.Bank.Id, account)).Value;
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into banks.linked_accounts (id, customer_id, bank, account_lookup, account_number, name, access, linked_at)
            values ({id}, {customer.Id}, {linked.Bank.Id}, {account}, {number}, {name}, {access}, {time.GetUtcNow()})
            on conflict (customer_id, account_lookup) do update set name = excluded.name, access = excluded.access, linked_at = excluded.linked_at
            """,
            cancellationToken);
        // The very first account is chosen by the database, also if it can't get money yet. That goes on record like any other choice.
        if (!receivesSomewhere && (CanReceive(linked.Bank.Id) || (before is null && await HasThePlaceAsync(id, cancellationToken))))
        {
            await SetReceivingAsync(id, linked.Bank.Id, cancellationToken);
        }

        var unused = before is not null && TryOpenAccess(before, out var old) ? permissions.Add(before.Bank, old) : null;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(LinkOutcome.Linked, unused);
    }

    /// <summary>The current customer's accounts, the oldest first. One that doesn't really belong to them is left out.</summary>
    public async Task<IReadOnlyList<UsableAccount>> AllAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await ReadAsync(cancellationToken);
    }

    /// <summary>The account where a customer gets money, read over the transaction of another module, which is for that customer now.</summary>
    /// <returns>Null if money arrives in none of them now.</returns>
    public async Task<UsableAccount?> FindReceivingAsync(DatabaseFacade transaction, Guid owner, CancellationToken cancellationToken)
    {
        _ = transaction.CurrentTransaction ?? throw new InvalidOperationException("Start a transaction first.");
        var row = await transaction.SqlQuery<ReceivingRow>(
            $"""
            select account.id, account.bank, account.account_lookup, account.account_number, account.name, account.access, account.linked_at
            from banks.linked_accounts account join banks.receiving_accounts receiving on receiving.account_id = account.id and receiving.is_chosen
            """).SingleOrDefaultAsync(cancellationToken);
        return row is not null && TryOpen(row.ToAccount(owner), isChosen: true, out var usable) && usable.Receives ? usable : null;
    }

    /// <summary>Lets money arrive in this account from now on, and in no other.</summary>
    public async Task<ReceiveOutcome> ReceiveAtAsync(Approval approval, Guid account, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.ReceiveAt(account));

        await using var transaction = await BeginChangeAsync(cancellationToken);
        if ((await ReadAsync(cancellationToken)).SingleOrDefault(one => one.Id == account) is not { } chosen)
        {
            return ReceiveOutcome.UnknownAccount;
        }

        if (!chosen.CanReceive)
        {
            return ReceiveOutcome.CannotReceive;
        }

        if (!chosen.IsChosen)
        {
            await SetReceivingAsync(account, chosen.Bank.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return ReceiveOutcome.Receives;
    }

    /// <summary>
    /// Forgets an account: its number, and what Payzo used it with. The permission at the bank still has to be given back
    /// afterwards, with <see cref="UnusedPermissions.GiveBackAsync"/>. A payment of the past has its own copy of what its
    /// history shows, and needs nothing from here.
    /// </summary>
    /// <param name="receiveAt">
    /// Where money arrives from then on. Only whoever removes the account where it should arrive now has to say it, and only if another one can
    /// get it: Payzo never chooses one of them by itself.
    /// </param>
    public async Task<RemoveResult> RemoveAsync(Approval approval, Guid account, Guid? receiveAt, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.RemoveAccount(account, receiveAt));

        await using var transaction = await BeginChangeAsync(cancellationToken);
        var all = await ReadAsync(cancellationToken);
        var others = all.Where(one => one.Id != account).ToList();
        var next = others.SingleOrDefault(one => one.Id == receiveAt);
        if (all.SingleOrDefault(one => one.Id == account) is not { } removed || (receiveAt is not null && next is null))
        {
            return new(RemoveOutcome.UnknownAccount);
        }

        if (next is { CanReceive: false })
        {
            return new(RemoveOutcome.CannotReceive);
        }

        if (removed.IsChosen && next is null && others.Any(one => one.CanReceive))
        {
            return new(RemoveOutcome.ChooseReceivingAccount);
        }

        // Payzo may still have to send its instruction, and for that it needs the permission. None begins after this question,
        // because whoever saves a payment takes the same turn (LinkedAccountsTurn.HoldLinkedAccountAsync).
        if (await payments.IsAnyFromAsync(database.Database, account, cancellationToken))
        {
            return new(RemoveOutcome.PaymentUnderway);
        }

        if (next is not null)
        {
            await SetReceivingAsync(next.Id, next.Bank.Id, cancellationToken);
        }
        else if (await HasThePlaceAsync(account, cancellationToken))
        {
            await LeaveReceivingAsync(account, cancellationToken);
        }

        await database.LinkedAccounts.Where(one => one.Id == account).ExecuteDeleteAsync(cancellationToken);
        var unused = permissions.Add(removed.Bank.Id, removed.Access);
        await database.SaveChangesAsync(cancellationToken);
        await AuditAsync(new AuditDetails.AccountRemoved(account, new(removed.Bank.Id)), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        Removed(customer.Id, account, removed.Bank.Id);
        return new(RemoveOutcome.Removed, unused);
    }

    /// <summary>
    /// Whatever changes the accounts of one customer waits here for its turn (<see cref="LinkedAccountsTurn"/>). The database
    /// refuses two receiving accounts or none anyway, but then one of two requests at the same moment would get an error.
    /// </summary>
    private async Task<IDbContextTransaction> BeginChangeAsync(CancellationToken cancellationToken)
    {
        var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.TakeLinkedAccountsTurnAsync(cancellationToken);
        return transaction;
    }

    private async Task<IReadOnlyList<UsableAccount>> ReadAsync(CancellationToken cancellationToken)
    {
        var accounts = await (
            from account in database.LinkedAccounts
            join receiving in database.ReceivingAccounts on account.CustomerId equals receiving.CustomerId
            orderby account.Id
            select new { Account = account, IsChosen = receiving.AccountId == account.Id && receiving.IsChosen }).AsNoTracking().ToListAsync(cancellationToken);
        return [.. accounts.Select(one => TryOpen(one.Account, one.IsChosen, out var usable) ? usable : null).OfType<UsableAccount>()];
    }

    private bool CanReceive(string bank) => banks.Find(bank)?.Connection.IsFitForPayments is true;

    /// <summary>Whether this is the account in the customer's row, chosen or not. It can't be deleted before another one is there.</summary>
    private Task<bool> HasThePlaceAsync(Guid account, CancellationToken cancellationToken) =>
        database.ReceivingAccounts.AnyAsync(mine => mine.CustomerId == customer.Id && mine.AccountId == account, cancellationToken);

    /// <summary>Whoever has an account has a row for this already: the database adds it with the first one.</summary>
    private async Task SetReceivingAsync(Guid account, string bank, CancellationToken cancellationToken)
    {
        await PointAtAsync(account, isChosen: true, cancellationToken);
        await AuditAsync(new AuditDetails.ReceivingAccountChanged(account, new(bank)), cancellationToken);
        ReceivesAt(customer.Id, account);
    }

    private Task<int> PointAtAsync(Guid account, bool isChosen, CancellationToken cancellationToken) =>
        database.ReceivingAccounts.Where(mine => mine.CustomerId == customer.Id)
            .ExecuteUpdateAsync(mine => mine.SetProperty(one => one.AccountId, account).SetProperty(one => one.IsChosen, isChosen), cancellationToken);

    /// <summary>Who changed where a customer's money goes, or from where it can come, stays on record (docs/adr/0006-audit-log.md).</summary>
    private Task AuditAsync(AuditDetails what, CancellationToken cancellationToken) =>
        audit.AddAsync(database.Database, new(AuditActor.Customer(customer.Id), PaymentId: null, LedgerEntryId: null, what), cancellationToken);

    /// <summary>
    /// For the last account that can get money. There can still be one that can't, such as one at a bank that Payzo doesn't reach now, or
    /// that was stopped. The database wants one of them to have this place, so the oldest gets it, with the note that nobody has chosen it. So
    /// no money arrives there, also not when its bank is back, until the person chooses it or links one that can get money.
    /// </summary>
    private async Task LeaveReceivingAsync(Guid account, CancellationToken cancellationToken)
    {
        var other = await database.LinkedAccounts.Where(one => one.Id != account).OrderBy(one => one.Id).Select(one => (Guid?)one.Id).FirstOrDefaultAsync(cancellationToken);
        if (other is not null)
        {
            await PointAtAsync(other.Value, isChosen: false, cancellationToken);
            return;
        }

        await database.ReceivingAccounts.Where(mine => mine.CustomerId == customer.Id).ExecuteDeleteAsync(cancellationToken);
    }

    private bool TryOpen(LinkedAccount account, bool isChosen, [NotNullWhen(true)] out UsableAccount? usable)
    {
        usable = null;
        if (banks.Find(account.Bank) is not { Bank: var bank })
        {
            return false; // a bank that Payzo doesn't reach any more
        }

        if (account.Name is not { } name)
        {
            return false; // linked by the version before this one, which didn't keep it. Nobody could see whom they pay.
        }

        try
        {
            usable = new(
                account.Id,
                bank,
                encryption.Decrypt(account.AccountNumber, Place(account.CustomerId, "account_number", account.Bank, account.AccountLookup)),
                encryption.Decrypt(name, Place(account.CustomerId, "name", account.Bank, account.AccountLookup)),
                encryption.Decrypt(account.Access, Place(account.CustomerId, "access", account.Bank, account.AccountLookup)),
                account.LinkedAt,
                isChosen,
                CanReceive(account.Bank));
            return true;
        }
        catch (CryptographicException)
        {
            BelongsToSomebodyElse(account.Id, account.CustomerId);
            return false;
        }
    }

    /// <summary>What an account was used with. It has to go back to the bank also when the rest of its row is of no use.</summary>
    private bool TryOpenAccess(LinkedAccount account, [NotNullWhen(true)] out string? access)
    {
        try
        {
            access = encryption.Decrypt(account.Access, Place("access", account.Bank, account.AccountLookup));
            return true;
        }
        catch (CryptographicException)
        {
            access = null;
            return false;
        }
    }

    private string Place(string column, string bank, string lookup) => Place(customer.Id, column, bank, lookup);

    private static string Place(Guid owner, string column, string bank, string lookup) => $"banks.linked_accounts.{column}/{owner}/{bank}/{lookup}";

    /// <summary>A linked account, as the database context of another module can read it.</summary>
    private sealed class ReceivingRow
    {
        public required Guid Id { get; init; }

        public required string Bank { get; init; }

        public required string AccountLookup { get; init; }

        public required string AccountNumber { get; init; }

        public required string? Name { get; init; }

        public required string Access { get; init; }

        public required DateTimeOffset LinkedAt { get; init; }

        public LinkedAccount ToAccount(Guid owner) => new()
        {
            Id = Id,
            CustomerId = owner,
            Bank = Bank,
            AccountLookup = AccountLookup,
            AccountNumber = new(AccountNumber),
            Name = Name is { } name ? new EncryptedText(name) : null,
            Access = new(Access),
            LinkedAt = LinkedAt,
        };
    }

    [LoggerMessage(LogLevel.Error, "The linked account {LinkId} was not linked by customer {CustomerId}, in whose name it is, so it isn't used. Somebody changed it in the database.")]
    private partial void BelongsToSomebodyElse(Guid linkId, Guid customerId);

    [LoggerMessage(LogLevel.Information, "Money for customer {CustomerId} arrives in the linked account {LinkId} from now on")]
    private partial void ReceivesAt(Guid customerId, Guid linkId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} removed the linked account {LinkId} at {Bank}")]
    private partial void Removed(Guid customerId, Guid linkId, string bank);
}
