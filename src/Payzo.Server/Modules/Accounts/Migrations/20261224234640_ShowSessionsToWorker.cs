using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261224234640_ShowSessionsToWorker : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Whoever is told something has to be signed in still on the phone where they read it. The worker sees that, and neither the hash
        // of the cookie nor anything else.
        migrationBuilder.Sql(
            """
            grant usage on schema accounts to payzo_worker;
            grant select (id, key_hash, customer_id, signed_in_at, last_used_at) on accounts.sessions to payzo_worker;
            """);
        migrationBuilder.ShowRowsToWorker("accounts.sessions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            drop policy own_rows_for_worker on accounts.sessions;
            revoke select (id, customer_id, signed_in_at, last_used_at) on accounts.sessions from payzo_worker;
            revoke usage on schema accounts from payzo_worker;
            """);
}
