using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222052708_AddCustomersAndSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "customers",
            schema: "accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                phone_lookup = table.Column<byte[]>(type: "bytea", nullable: false),
                phone = table.Column<byte[]>(type: "bytea", nullable: false),
                name = table.Column<byte[]>(type: "bytea", nullable: true),
                pin_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                pin_tries = table.Column<int>(type: "integer", nullable: false),
                last_pin_try_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                adult_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_customers", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "sessions",
            schema: "accounts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                signed_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sessions", x => x.id);
                table.UniqueConstraint("ak_sessions_id_customer_id", x => new { x.id, x.customer_id });
                table.ForeignKey(
                    name: "fk_sessions_customers_customer_id",
                    column: x => x.customer_id,
                    principalSchema: "accounts",
                    principalTable: "customers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "session_tokens",
            schema: "accounts",
            columns: table => new
            {
                hash = table.Column<byte[]>(type: "bytea", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                generation = table.Column<int>(type: "integer", nullable: false),
                retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_session_tokens", x => x.hash);
                table.ForeignKey(
                    name: "fk_session_tokens_sessions_session_id_customer_id",
                    columns: x => new { x.session_id, x.customer_id },
                    principalSchema: "accounts",
                    principalTable: "sessions",
                    principalColumns: new[] { "id", "customer_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_customers_phone_lookup",
            schema: "accounts",
            table: "customers",
            column: "phone_lookup",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_session_tokens_session_id_customer_id",
            schema: "accounts",
            table: "session_tokens",
            columns: new[] { "session_id", "customer_id" });

        migrationBuilder.CreateIndex(
            name: "ix_sessions_customer_id",
            schema: "accounts",
            table: "sessions",
            column: "customer_id");

        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.customers", customerColumn: "id");
        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.sessions");
        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.session_tokens");

        // The door for signing in (CustomerDirectory.FindIdAsync): while nobody is signed in, a transaction that
        // names the lookup of one phone number can read that customer's row, and change nothing.
        migrationBuilder.Sql(
            """
            create policy sign_in on accounts.customers for select to payzo_app
              using (phone_lookup = (select decode(nullif(current_setting('payzo.phone_lookup', true), ''), 'hex')));
            """);

        migrationBuilder.Sql(
            """
            grant select, insert, update (pin_tries, last_pin_try_at) on accounts.customers to payzo_app;
            grant select, insert, update (last_used_at), delete on accounts.sessions to payzo_app;
            grant select, insert, update (retired_at), delete on accounts.session_tokens to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "session_tokens",
            schema: "accounts");

        migrationBuilder.DropTable(
            name: "sessions",
            schema: "accounts");

        migrationBuilder.DropTable(
            name: "customers",
            schema: "accounts");
    }
}
