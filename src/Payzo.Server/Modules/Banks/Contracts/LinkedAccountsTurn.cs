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
    /// <summary>Waits until nobody else changes this customer's accounts.</summary>
    public static Task TakeLinkedAccountsTurnAsync(this DatabaseFacade transaction, CancellationToken cancellationToken) =>
        transaction.ExecuteSqlAsync(
            $"select pg_advisory_xact_lock(hashtextextended('banks.linked_accounts/' || current_setting({RowLevelSecurity.CustomerSetting}), 0))", cancellationToken);

    /// <summary>Takes the turn, and says whether the customer still has this account. If so, it stays until the transaction ends.</summary>
    /// <param name="transaction">The database of the module that needs the account.</param>
    /// <param name="account">The id of the linked account.</param>
    public static async Task<bool> HoldLinkedAccountAsync(this DatabaseFacade transaction, Guid account, CancellationToken cancellationToken)
    {
        // Never in one statement with the turn: a statement sees what was there when it began, so before the wait.
        return await transaction.SqlQuery<bool>($"select exists (select from (select pg_advisory_xact_lock(hashtextextended('banks.linked_accounts/' || current_setting({RowLevelSecurity.CustomerSetting}), 0)) is null as turn offset 0) t, banks.linked_accounts where id = {account} and turn is not null) as \"Value\"").SingleAsync(cancellationToken);
    }
}
