using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222013121_AddWelcomeMessages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "accounts");

        migrationBuilder.CreateTable(
            name: "welcome_messages",
            schema: "accounts",
            columns: table => new
            {
                language = table.Column<string>(type: "text", nullable: false),
                message = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_welcome_messages", x => x.language);
            });

        migrationBuilder.InsertData(
            schema: "accounts",
            table: "welcome_messages",
            columns: new[] { "language", "message" },
            values: new object[] { "ar", "أهلاً بك في بايزو" });

        // The server signs in as payzo_app, which can only do what a migration grants it.
        migrationBuilder.Sql("grant usage on schema accounts to payzo_app;");
        migrationBuilder.Sql("grant select on accounts.welcome_messages to payzo_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "welcome_messages",
            schema: "accounts");
    }
}
