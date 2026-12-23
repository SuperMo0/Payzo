using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Payzo.Server.Database;

internal static class ForAnotherCustomer
{
    /// <summary>
    /// For what touches two people and has to be saved in one go, such as a payment with a record for each side. A transaction
    /// is for one customer at a time. This makes it for another one, does something, and makes it for the first one again.
    /// So the database never shows both sides at once, and no policy has to allow it (docs/adr/0001-row-level-security.md).
    /// </summary>
    /// <param name="database">In a transaction for the current customer.</param>
    /// <param name="other">Whose rows to work on. Take it from a row that the server itself has sealed, never from a request.</param>
    public static async Task AsCustomerAsync(this DatabaseFacade database, Guid other, CurrentCustomer current, Func<Task> run, CancellationToken cancellationToken)
    {
        _ = database.CurrentTransaction ?? throw new InvalidOperationException("Start a transaction first.");
        await SetAsync(other);
        await run();
        await SetAsync(current.Id); // after an exception, the transaction is of no use any more

        Task SetAsync(Guid id) => database.ExecuteSqlAsync($"select set_config({RowLevelSecurity.CustomerSetting}, {id.ToString()}, true)", cancellationToken);
    }
}
