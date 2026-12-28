using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Banks.Migrations;

/// <inheritdoc />
public partial class _20261228020118_AddSeenKeys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "seen_keys",
            schema: "banks",
            columns: table => new
            {
                connection = table.Column<string>(type: "text", nullable: false),
                fingerprint = table.Column<string>(type: "text", nullable: false),
                seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_seen_keys", x => new { x.connection, x.fingerprint });
            });

        migrationBuilder.OnlyAddRowsTo("banks.seen_keys");
        migrationBuilder.Sql("grant select on banks.seen_keys to payzo_app;"); // "on conflict" has to see the row that is there
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "seen_keys",
            schema: "banks");
    }
}
