using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Database;

namespace Payzo.Server.Modules.Banks.Contracts;

/// <summary>
/// The linked accounts of one customer change one after the other, on all copies of the server. Whoever changes them takes a
/// turn first, and so does whoever needs one to stay for a moment, such as a payment that is being saved. A turn is taken in a
/// transaction of any module, of the customer that this transaction is for, and lasts until the transaction ends. It takes no
/// other connection, because a request that holds one and waits for a second can stop the whole server.
/// </summary>
internal static class LinkedAccountsTurn
{
    /// <summary>
    /// Waits until nobody else changes this customer's accounts. Whoever needs a lock of their own too takes that one first, and
    /// whoever changes accounts never takes theirs. Otherwise two could wait for each other for ever.
    /// </summary>
    public static async Task TakeLinkedAccountsTurnAsync(this DatabaseFacade transaction, CancellationToken cancellationToken)
    {
        // Under a stricter level, a transaction sees for its whole life what was there at its beginning, so before the wait.
        var seesWhatIsNew = await transaction.SqlQuery<bool>(
            $"""
            select current_setting('transaction_isolation') = 'read committed' as "Value"
            from pg_advisory_xact_lock(hashtextextended('banks.linked_accounts/' || current_setting({RowLevelSecurity.CustomerSetting}), 0))
            """).SingleAsync(cancellationToken);
        if (!seesWhatIsNew)
        {
            throw new InvalidOperationException("A turn says nothing in a transaction that doesn't see what others have saved meanwhile. Use READ COMMITTED.");
        }
    }

    /// <summary>Takes the turn, and says whether the customer still has this account. If so, it stays until the transaction ends.</summary>
    /// <param name="transaction">The database of the module that needs the account.</param>
    /// <param name="account">The id of the linked account.</param>
    public static async Task<bool> HoldLinkedAccountAsync(this DatabaseFacade transaction, Guid account, CancellationToken cancellationToken)
    {
        await transaction.TakeLinkedAccountsTurnAsync(cancellationToken);

        // Never in one statement with the turn: a statement sees what was there when it began, so before the wait.
        return await transaction.SqlQuery<bool>($"select exists (select from banks.linked_accounts where id = {account}) as \"Value\"").SingleAsync(cancellationToken);
    }
}
