using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>
/// The server may already read and add whole rows of both tables, so there is nothing to grant. It may not change the new column
/// afterwards.
/// </summary>
public partial class _20261223055220_AddSendingLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "name_is_checked",
            schema: "payments",
            table: "payments",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "name_is_checked",
            schema: "payments",
            table: "intents",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.CreateIndex(
            name: "ix_payments_customer_id_approved_at",
            schema: "payments",
            table: "payments",
            columns: new[] { "customer_id", "approved_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_payments_customer_id_approved_at",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "name_is_checked",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "name_is_checked",
            schema: "payments",
            table: "intents");
    }
}
