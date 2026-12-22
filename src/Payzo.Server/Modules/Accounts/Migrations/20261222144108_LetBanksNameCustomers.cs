using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222144108_LetBanksNameCustomers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("grant update (name) on accounts.customers to payzo_app;");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("revoke update (name) on accounts.customers from payzo_app;");
}
