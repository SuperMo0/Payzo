using Microsoft.EntityFrameworkCore.Migrations;

namespace Payzo.Server.Database;

/// <summary>
/// For a table whose rows are only ever added, such as the ledger's. The server's role gets the right to add some and no
/// other, not even to read them: if it has to, the migration says so. A trigger refuses everybody else too, also the owner
/// of the table. An administrator can switch a trigger off. docs/adr/0006-audit-log.md says how that is noticed.
/// </summary>
internal static class AppendOnly
{
    /// <param name="migration">The migration that creates the table.</param>
    /// <param name="table">The table with its schema, such as <c>ledger.entries</c>.</param>
    public static void OnlyAddRowsTo(this MigrationBuilder migration, string table)
    {
        var schema = table.Split('.')[0];
        // Once for each statement, so that it also refuses one that finds no row, and emptying the whole table.
        migration.Sql(
            $"""
            create or replace function {schema}.refuse_to_change() returns trigger language plpgsql set search_path = '' as $$
            begin
              raise exception 'Rows of %.% are only ever added.', tg_table_schema, tg_table_name using errcode = 'restrict_violation';
            end $$;
            create trigger only_added before update or delete or truncate on {table}
              for each statement execute function {schema}.refuse_to_change();
            grant select, insert on {table} to payzo_app;
            """);
    }
}
