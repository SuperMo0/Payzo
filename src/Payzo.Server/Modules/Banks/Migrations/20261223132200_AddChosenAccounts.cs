using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Banks.Migrations;

/// <inheritdoc />
public partial class _20261223132200_AddChosenAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Yes for everybody who is here: each has the first account that they linked, or one that they chose. It is also right for the row that the
        // database adds with a first account, and for what the version of the server before this one writes while a release goes out.
        migrationBuilder.AddColumn<bool>(
            name: "is_chosen",
            schema: "banks",
            table: "receiving_accounts",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        // It changes together with the account, and the server may change nothing else in this table.
        migrationBuilder.Sql("grant update (is_chosen) on banks.receiving_accounts to payzo_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "is_chosen",
            schema: "banks",
            table: "receiving_accounts");
    }
}
