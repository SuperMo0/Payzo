using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222025630_AddEnglishWelcome : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            schema: "accounts",
            table: "welcome_messages",
            columns: new[] { "language", "message" },
            values: new object[] { "en", "Welcome to Payzo" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            schema: "accounts",
            table: "welcome_messages",
            keyColumn: "language",
            keyValue: "en");
    }
}
