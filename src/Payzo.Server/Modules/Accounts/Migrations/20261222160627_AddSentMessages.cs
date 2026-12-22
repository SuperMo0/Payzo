using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222160627_AddSentMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "sent_messages",
            schema: "accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                channel = table.Column<string>(type: "text", nullable: false),
                masked_phone = table.Column<string>(type: "text", nullable: false),
                result = table.Column<string>(type: "text", nullable: false),
                cost_usd = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                is_refunded = table.Column<bool>(type: "boolean", nullable: false),
                provider_id = table.Column<string>(type: "text", nullable: true),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sent_messages", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_sent_messages_sent_at",
            schema: "accounts",
            table: "sent_messages",
            column: "sent_at");

        // It names no customer and holds only masked numbers, so it has no policy. What was sent, and when, never changes.
        migrationBuilder.Sql(
            """
            grant select, insert, update (result, cost_usd, is_refunded, provider_id, reported_at)
              on accounts.sent_messages to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "sent_messages",
            schema: "accounts");
    }
}
