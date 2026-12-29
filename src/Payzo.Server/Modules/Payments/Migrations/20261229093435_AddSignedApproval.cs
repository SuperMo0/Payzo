using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>
/// Adds an empty column, and nothing is written into the rows that are there. A server from before this release doesn't name the column, so it goes on
/// saving payments beside a new one. The change needs the table for itself for a moment. Whoever pays while it waits for that would wait behind it. So it
/// gives up after three seconds, and nothing has changed then. Less would be too short: when PostgreSQL is just cleaning up the table by itself, it gives
/// way only after one.
/// </summary>
public partial class _20261229093435_AddSignedApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("set local lock_timeout = '3s';");
        migrationBuilder.AddColumn<string>(
            name: "signed_approval",
            schema: "payments",
            table: "payments",
            type: "text",
            nullable: true);
        // The server may already read and add whole rows. This is for emptying it once no order can go out any more.
        migrationBuilder.Sql(
            """
            grant update (signed_approval) on payments.payments to payzo_app;
            set local lock_timeout to default;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "signed_approval",
            schema: "payments",
            table: "payments");
    }
}
