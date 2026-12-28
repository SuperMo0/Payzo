using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261228064128_AddBankNews : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_payments_next_at",
            schema: "payments",
            table: "payments");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "first_told_at",
            schema: "payments",
            table: "payments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "quiet_until",
            schema: "payments",
            table: "payments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "told_at",
            schema: "payments",
            table: "payments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "lines",
            schema: "payments",
            columns: table => new
            {
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                side = table.Column<string>(type: "text", nullable: false),
                reference = table.Column<string>(type: "text", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_lines", x => new { x.payment_id, x.side, x.reference });
                table.ForeignKey(
                    name: "fk_lines_payments_payment_id",
                    column: x => x.payment_id,
                    principalSchema: "payments",
                    principalTable: "payments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_payments_next_at",
            schema: "payments",
            table: "payments",
            column: "next_at",
            filter: "state in ('sending', 'checking', 'settled') or told_at is not null");

        migrationBuilder.CreateIndex(
            name: "ix_lines_customer_id",
            schema: "payments",
            table: "lines",
            column: "customer_id");

        migrationBuilder.ShowRowsOnlyToTheirCustomer("payments.lines");
        migrationBuilder.OnlyAddRowsTo("payments.lines");
        migrationBuilder.Sql(
            """
            grant select on payments.lines to payzo_app;
            grant update (told_at, first_told_at, quiet_until) on payments.payments to payzo_app;

            -- The door for whoever takes care of payments also shows one that has ended, as long as nobody has asked what its bank meant.
            alter policy unfinished on payments.payments
              using ((state in ('sending', 'checking', 'settled') or told_at is not null) and (select current_setting('payzo.looks_for_unfinished', true)) = 'yes');

            -- The door for a bank that names a payment: it shows the one with exactly this UETR, and nothing can list them (ToldPayments).
            create policy by_reference on payments.payments for select to payzo_app
              using (uetr = (select nullif(current_setting('payzo.payment_uetr', true), '')::uuid));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            drop policy by_reference on payments.payments;
            alter policy unfinished on payments.payments
              using (state in ('sending', 'checking', 'settled') and (select current_setting('payzo.looks_for_unfinished', true)) = 'yes');
            """);

        migrationBuilder.DropTable(
            name: "lines",
            schema: "payments");

        migrationBuilder.DropIndex(
            name: "ix_payments_next_at",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "first_told_at",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "quiet_until",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "told_at",
            schema: "payments",
            table: "payments");

        migrationBuilder.CreateIndex(
            name: "ix_payments_next_at",
            schema: "payments",
            table: "payments",
            column: "next_at",
            filter: "state in ('sending', 'checking', 'settled')");
    }
}
