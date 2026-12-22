using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Banks.Migrations;

/// <inheritdoc />
public partial class _20261222111937_AddLinkedAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "banks");

        migrationBuilder.CreateTable(
            name: "bank_customers",
            schema: "banks",
            columns: table => new
            {
                person_lookup = table.Column<string>(type: "text", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bank_customers", x => x.person_lookup);
            });

        migrationBuilder.CreateTable(
            name: "linked_accounts",
            schema: "banks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                account_lookup = table.Column<string>(type: "text", nullable: false),
                account_number = table.Column<string>(type: "text", nullable: false),
                access = table.Column<string>(type: "text", nullable: false),
                linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_linked_accounts", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_bank_customers_customer_id_bank",
            schema: "banks",
            table: "bank_customers",
            columns: new[] { "customer_id", "bank" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_linked_accounts_customer_id_account_lookup",
            schema: "banks",
            table: "linked_accounts",
            columns: new[] { "customer_id", "account_lookup" },
            unique: true);

        migrationBuilder.ShowRowsOnlyToTheirCustomer("banks.linked_accounts");
        migrationBuilder.ShowRowsOnlyToTheirCustomer("banks.bank_customers");

        migrationBuilder.Sql(
            """
            grant usage on schema banks to payzo_app;
            grant select, insert, update (access, linked_at) on banks.linked_accounts to payzo_app;
            grant select, insert on banks.bank_customers to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "bank_customers",
            schema: "banks");

        migrationBuilder.DropTable(
            name: "linked_accounts",
            schema: "banks");
    }
}
