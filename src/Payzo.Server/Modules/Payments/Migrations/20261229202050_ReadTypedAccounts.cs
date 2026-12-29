using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261229202050_ReadTypedAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Nothing is written into the new columns yet. This release can read what the next ones write there, so that its copies can take care of it while
        // both run. The server may add rows to these tables, whole ones, and change none of these columns, so there is nothing to grant.
        migrationBuilder.AddColumn<Guid>(
            name: "payer_id",
            schema: "payments",
            table: "records",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "to_account_ending",
            schema: "payments",
            table: "records",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "to_bank",
            schema: "payments",
            table: "records",
            type: "text",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "to_account_lookup",
            schema: "payments",
            table: "payments",
            type: "text",
            nullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "intents",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "to_account_lookup",
            schema: "payments",
            table: "intents",
            type: "text",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_payments_customer_id_to_account_lookup",
            schema: "payments",
            table: "payments",
            columns: new[] { "customer_id", "to_account_lookup" },
            filter: "to_account_lookup is not null");

        migrationBuilder.AddCheckConstraint(
            name: "ck_payments_recipient",
            schema: "payments",
            table: "payments",
            sql: "recipient_id is not null or to_account_lookup is not null");

        migrationBuilder.AddCheckConstraint(
            name: "ck_intents_recipient",
            schema: "payments",
            table: "intents",
            sql: "recipient_id is not null or to_account_lookup is not null");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_payments_customer_id_to_account_lookup",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropCheckConstraint(
            name: "ck_payments_recipient",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropCheckConstraint(
            name: "ck_intents_recipient",
            schema: "payments",
            table: "intents");

        migrationBuilder.DropColumn(
            name: "payer_id",
            schema: "payments",
            table: "records");

        migrationBuilder.DropColumn(
            name: "to_account_ending",
            schema: "payments",
            table: "records");

        migrationBuilder.DropColumn(
            name: "to_bank",
            schema: "payments",
            table: "records");

        migrationBuilder.DropColumn(
            name: "to_account_lookup",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "to_account_lookup",
            schema: "payments",
            table: "intents");

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "intents",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
