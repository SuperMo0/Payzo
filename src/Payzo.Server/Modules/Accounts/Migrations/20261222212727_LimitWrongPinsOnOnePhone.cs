using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222212727_LimitWrongPinsOnOnePhone : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "wrong_pins_in_all",
            schema: "accounts",
            table: "sessions",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql("grant update (wrong_pins_in_all) on accounts.sessions to payzo_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "wrong_pins_in_all",
            schema: "accounts",
            table: "sessions");
    }
}
