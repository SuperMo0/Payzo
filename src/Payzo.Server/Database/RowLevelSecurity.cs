using Microsoft.EntityFrameworkCore.Migrations;

namespace Payzo.Server.Database;

/// <summary>
/// Makes the database itself keep customers apart: a query that forgets its filter still finds only the
/// rows of the customer its transaction is for, and none if there is no customer. A migration calls this for
/// every new table with rows of customers, and <c>RowLevelSecurityTests</c> fails if one doesn't.
/// </summary>
internal static class RowLevelSecurity
{
    /// <summary>Holds the id of the <see cref="CurrentCustomer"/>, until the end of the transaction.</summary>
    public const string CustomerSetting = "payzo.customer_id";

    /// <summary>
    /// The same for the worker, which has a user of its own in the database: in a transaction for a customer it reaches the rows of
    /// that customer, and no others. What it may do with them, the migration grants beside this, as narrow as it can.
    /// </summary>
    public static void ShowRowsToWorker(this MigrationBuilder migration, string table) =>
        migration.Sql(
            $"""
            create policy own_rows_for_worker on {table} to payzo_worker
              using (customer_id = (select nullif(current_setting('{CustomerSetting}', true), '')::uuid));
            """);

    /// <param name="migration">The migration that creates the table.</param>
    /// <param name="table">The table with its schema, such as <c>payments.payments</c>.</param>
    /// <param name="customerColumn">The column that says whose row it is. It needs an index.</param>
    public static void ShowRowsOnlyToTheirCustomer(
        this MigrationBuilder migration, string table, string customerColumn = "customer_id") =>
        // "force" holds even for the owner of the table. After a transaction the setting is an empty text, not null.
        migration.Sql(
            $"""
            alter table {table} enable row level security;
            alter table {table} force row level security;
            create policy own_rows on {table} to payzo_app
              using ({customerColumn} = (select nullif(current_setting('{CustomerSetting}', true), '')::uuid));
            """);
}
