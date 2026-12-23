using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261223111245_AddMoneyBack : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "came_back",
            schema: "gateway",
            table: "payment_orders",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "came_back",
            schema: "gateway",
            table: "payment_orders");
    }
}
