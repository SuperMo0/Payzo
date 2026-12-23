using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Banks.Migrations;

/// <inheritdoc />
public partial class _20261223105431_AddKeptMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "kept_messages",
            schema: "banks",
            columns: table => new
            {
                sender = table.Column<string>(type: "text", nullable: false),
                number = table.Column<string>(type: "text", nullable: false),
                fingerprint = table.Column<string>(type: "text", nullable: false),
                connection = table.Column<string>(type: "text", nullable: false),
                kind = table.Column<string>(type: "text", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                report = table.Column<string>(type: "text", nullable: true),
                checked_with = table.Column<string>(type: "jsonb", nullable: false),
                message = table.Column<string>(type: "text", nullable: false),
                kept_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_kept_messages", x => new { x.sender, x.number });
            });

        migrationBuilder.CreateIndex(
            name: "ix_kept_messages_payment_id",
            schema: "banks",
            table: "kept_messages",
            column: "payment_id");

        // The server adds messages, and sees of each only what tells it whether it has that one already. It has no right to the message
        // itself, and no key for it either (ADR 0010).
        migrationBuilder.OnlyAddRowsTo("banks.kept_messages");
        migrationBuilder.Sql("drop trigger only_added on banks.kept_messages");
        migrationBuilder.Sql("grant select (sender, number, fingerprint) on banks.kept_messages to payzo_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "kept_messages",
            schema: "banks");

        migrationBuilder.Sql("drop function banks.refuse_to_change");
    }
}
