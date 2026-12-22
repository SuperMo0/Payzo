using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222084735_AddCustomersAndSessions : Migration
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
                phone = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: true),
                adult_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                phone_lookup = table.Column<string>(type: "text", nullable: false),
                pin_hash = table.Column<string>(type: "text", nullable: false),
                security_stamp = table.Column<string>(type: "text", nullable: false),
                concurrency_stamp = table.Column<string>(type: "text", nullable: false),
                pin_paused_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                wrong_pins = table.Column<int>(type: "integer", nullable: false)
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
                key_hash = table.Column<string>(type: "text", nullable: false),
                ticket = table.Column<string>(type: "text", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                signed_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sessions", x => x.id);
                table.ForeignKey(
                    name: "fk_sessions_customers_customer_id",
                    column: x => x.customer_id,
                    principalSchema: "accounts",
                    principalTable: "customers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_customers_phone_lookup",
            schema: "accounts",
            table: "customers",
            column: "phone_lookup",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_sessions_customer_id",
            schema: "accounts",
            table: "sessions",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_key_hash",
            schema: "accounts",
            table: "sessions",
            column: "key_hash",
            unique: true);

        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.customers", customerColumn: "id");
        migrationBuilder.ShowRowsOnlyToTheirCustomer("accounts.sessions");

        // The two doors for finding out who somebody is. While nobody is known, a transaction can read one row, and
        // change nothing: the customer whose phone number has this lookup (CustomerDirectory.FindIdAsync), and the
        // session whose key has this hash (SessionStore.RetrieveAsync).
        migrationBuilder.Sql(
            """
            create policy sign_in on accounts.customers for select to payzo_app
              using (phone_lookup = (select nullif(current_setting('payzo.phone_lookup', true), '')));
            create policy session_key on accounts.sessions for select to payzo_app
              using (key_hash = (select nullif(current_setting('payzo.session_key_hash', true), '')));
            """);

        migrationBuilder.Sql(
            """
            grant select, insert, update (wrong_pins, pin_paused_until, concurrency_stamp) on accounts.customers to payzo_app;
            grant select, insert, update (key_hash, ticket, last_used_at), delete on accounts.sessions to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "sessions",
            schema: "accounts");

        migrationBuilder.DropTable(
            name: "customers",
            schema: "accounts");
    }
}
