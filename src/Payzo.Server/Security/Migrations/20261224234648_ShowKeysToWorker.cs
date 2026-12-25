using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Security.Migrations;

/// <inheritdoc />
public partial class _20261224234648_ShowKeysToWorker : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // It reads names and addresses, to tell people what happened. Like the server, it can't add a key.
        migrationBuilder.Sql(
            """
            grant usage on schema security to payzo_worker;
            grant select on security.data_protection_keys to payzo_worker;
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            revoke all on security.data_protection_keys from payzo_worker;
            revoke usage on schema security from payzo_worker;
            """);
}
