using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261223055356_AddArrivals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "has_arrived",
            schema: "gateway",
            table: "payment_orders",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // Until now, the gateway said of each payment in the books that it had arrived. What it said is final.
        migrationBuilder.Sql("update gateway.payment_orders set has_arrived = true where was_booked;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "has_arrived",
            schema: "gateway",
            table: "payment_orders");
    }
}
