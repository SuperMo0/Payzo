using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222111321_AddPasskeysAndLock : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "active_at",
            schema: "accounts",
            table: "sessions",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "passkey_id",
            schema: "accounts",
            table: "sessions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "passkeys",
            schema: "accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                credential_hash = table.Column<string>(type: "text", nullable: false),
                data = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_passkeys", x => x.id);
                table.ForeignKey(
                    name: "fk_passkeys_customers_customer_id",
                    column: x => x.customer_id,
                    principalSchema: "accounts",
                    principalTable: "customers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_sessions_passkey_id",
            schema: "accounts",
            table: "sessions",
            column: "passkey_id");

        migrationBuilder.CreateIndex(
            name: "ix_passkeys_credential_hash",
            schema: "accounts",
            table: "passkeys",
            column: "credential_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_passkeys_customer_id",
            schema: "accounts",
            table: "passkeys",
            column: "customer_id");

        migrationBuilder.AddForeignKey(
            name: "fk_sessions_passkeys_passkey_id",
            schema: "accounts",
            table: "sessions",
            column: "passkey_id",
            principalSchema: "accounts",
            principalTable: "passkeys",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.passkeys");

        // Phones that are signed in already have no time of last use, so they are locked until their owner unlocks them.
        migrationBuilder.Sql(
            """
            grant select, insert, update (data), delete on accounts.passkeys to payzo_app;
            grant update (active_at, passkey_id) on accounts.sessions to payzo_app;
            grant update (pin_hash, security_stamp) on accounts.customers to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("revoke update (pin_hash, security_stamp) on accounts.customers from payzo_app;");

        migrationBuilder.DropForeignKey(
            name: "fk_sessions_passkeys_passkey_id",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropTable(
            name: "passkeys",
            schema: "accounts");

        migrationBuilder.DropIndex(
            name: "ix_sessions_passkey_id",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "active_at",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "passkey_id",
            schema: "accounts",
            table: "sessions");
    }
}
