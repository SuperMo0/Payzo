using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261223021800_AddPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "payments");

        migrationBuilder.CreateTable(
            name: "events",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "text", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_events", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "first_results",
            schema: "payments",
            columns: table => new
            {
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<Guid>(type: "uuid", nullable: false),
                fingerprint = table.Column<string>(type: "text", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                body = table.Column<string>(type: "text", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_first_results", x => new { x.customer_id, x.key });
            });

        migrationBuilder.CreateTable(
            name: "intents",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_bank = table.Column<string>(type: "text", nullable: false),
                from_account = table.Column<string>(type: "text", nullable: false),
                recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                to_bank = table.Column<string>(type: "text", nullable: false),
                to_account = table.Column<string>(type: "text", nullable: false),
                recipient_name = table.Column<string>(type: "text", nullable: false),
                note = table.Column<string>(type: "text", nullable: true),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "text", nullable: false),
                fee = table.Column<long>(type: "bigint", nullable: false),
                made_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                seal = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_intents", x => x.id);
                table.CheckConstraint("ck_intents_amount", "amount > 0 and fee >= 0");
                table.CheckConstraint("ck_intents_currency", "currency = 'SYP'");
            });

        migrationBuilder.CreateTable(
            name: "records",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                is_incoming = table.Column<bool>(type: "boolean", nullable: false),
                person = table.Column<string>(type: "text", nullable: false),
                note = table.Column<string>(type: "text", nullable: true),
                bank = table.Column<string>(type: "text", nullable: false),
                account_ending = table.Column<string>(type: "text", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "text", nullable: false),
                fee = table.Column<long>(type: "bigint", nullable: false),
                state = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                left_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                back_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                amount_back = table.Column<long>(type: "bigint", nullable: true),
                seal = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_records", x => x.id);
                table.CheckConstraint("ck_records_amount", "amount > 0 and fee >= 0 and amount_back between 0 and amount");
                table.CheckConstraint("ck_records_currency", "currency = 'SYP'");
                table.CheckConstraint("ck_records_state", "state in ('sending', 'checking', 'settled', 'completed', 'refused', 'returned', 'stopped')");
            });

        migrationBuilder.CreateTable(
            name: "reports",
            schema: "payments",
            columns: table => new
            {
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                reason = table.Column<string>(type: "text", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reports", x => new { x.payment_id, x.reason });
            });

        migrationBuilder.CreateTable(
            name: "payments",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_id = table.Column<Guid>(type: "uuid", nullable: false),
                intent_id = table.Column<Guid>(type: "uuid", nullable: false),
                uetr = table.Column<Guid>(type: "uuid", nullable: false),
                from_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_bank = table.Column<string>(type: "text", nullable: false),
                from_account = table.Column<string>(type: "text", nullable: false),
                to_bank = table.Column<string>(type: "text", nullable: false),
                to_account = table.Column<string>(type: "text", nullable: false),
                payer_name = table.Column<string>(type: "text", nullable: false),
                note = table.Column<string>(type: "text", nullable: true),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "text", nullable: false),
                fee = table.Column<long>(type: "bigint", nullable: false),
                approved_with = table.Column<string>(type: "text", nullable: false),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                seal = table.Column<string>(type: "text", nullable: false),
                state = table.Column<string>(type: "text", nullable: false),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                heard_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                forbidden_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                left_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payments", x => x.id);
                table.CheckConstraint("ck_payments_amount", "amount > 0 and fee >= 0");
                table.CheckConstraint("ck_payments_currency", "currency = 'SYP'");
                table.CheckConstraint("ck_payments_state", "state in ('sending', 'checking', 'settled', 'completed', 'refused', 'returned', 'stopped')");
                table.ForeignKey(
                    name: "fk_payments_intents_intent_id",
                    column: x => x.intent_id,
                    principalSchema: "payments",
                    principalTable: "intents",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "steps",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                state = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                bank_code = table.Column<string>(type: "text", nullable: true),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_steps", x => x.id);
                table.CheckConstraint("ck_steps_state", "state in ('sending', 'checking', 'settled', 'completed', 'refused', 'returned', 'stopped')");
                table.ForeignKey(
                    name: "fk_steps_payments_payment_id",
                    column: x => x.payment_id,
                    principalSchema: "payments",
                    principalTable: "payments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_events_payment_id",
            schema: "payments",
            table: "events",
            column: "payment_id");

        migrationBuilder.CreateIndex(
            name: "ix_intents_customer_id",
            schema: "payments",
            table: "intents",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "ix_payments_customer_id_recipient_id",
            schema: "payments",
            table: "payments",
            columns: new[] { "customer_id", "recipient_id" });

        migrationBuilder.CreateIndex(
            name: "ix_payments_intent_id",
            schema: "payments",
            table: "payments",
            column: "intent_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_payments_next_at",
            schema: "payments",
            table: "payments",
            column: "next_at",
            filter: "state in ('sending', 'checking', 'settled')");

        migrationBuilder.CreateIndex(
            name: "ix_payments_uetr",
            schema: "payments",
            table: "payments",
            column: "uetr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_records_customer_id_id",
            schema: "payments",
            table: "records",
            columns: new[] { "customer_id", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_records_customer_id_payment_id",
            schema: "payments",
            table: "records",
            columns: new[] { "customer_id", "payment_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_reports_customer_id",
            schema: "payments",
            table: "reports",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "ix_steps_customer_id",
            schema: "payments",
            table: "steps",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "ix_steps_one_ending",
            schema: "payments",
            table: "steps",
            column: "payment_id",
            unique: true,
            filter: "state in ('completed', 'refused', 'returned', 'stopped')");

        migrationBuilder.CreateIndex(
            name: "ix_steps_payment_id",
            schema: "payments",
            table: "steps",
            column: "payment_id");

        foreach (var table in (string[])["intents", "payments", "steps", "records", "reports", "first_results"])
        {
            migrationBuilder.ShowRowsOnlyToTheirCustomer($"payments.{table}");
        }

        migrationBuilder.Sql("grant usage on schema payments to payzo_app;");
        migrationBuilder.OnlyAddRowsTo("payments.steps");
        // An intent never changes, and of a payment only how it stands. Whom it goes to and how much it is, nobody can change.
        migrationBuilder.Sql(
            """
            grant select, insert, delete on payments.intents to payzo_app;
            grant select, insert, update (state, sent_at, heard_at, forbidden_at, left_at, next_at) on payments.payments to payzo_app;
            grant select, insert, update (state, reason, changed_at, left_at, back_at, amount_back) on payments.records to payzo_app;
            grant select, insert on payments.reports to payzo_app;
            grant insert on payments.events to payzo_app;
            grant select, insert, delete on payments.first_results to payzo_app;

            -- The door for whoever takes care of payments until they have an ending, for all customers (CarryPayments). It only
            -- shows them. What is done with one is done in a transaction for its payer.
            create policy unfinished on payments.payments for select to payzo_app
              using (state in ('sending', 'checking', 'settled') and (select current_setting('payzo.looks_for_unfinished', true)) = 'yes');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "events",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "first_results",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "records",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "reports",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "steps",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "payments",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "intents",
            schema: "payments");

        migrationBuilder.Sql("drop function payments.refuse_to_change");
    }
}
