using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261222212327_AddPaymentOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "payment_orders",
            schema: "gateway",
            columns: table => new
            {
                partner = table.Column<string>(type: "text", nullable: false),
                reference = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                instruction = table.Column<string>(type: "text", nullable: false),
                counts_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                open_calls = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                was_booked = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                refusal = table.Column<string>(type: "text", nullable: true),
                received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_orders", x => new { x.partner, x.reference });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment_orders",
            schema: "gateway");
    }
}
