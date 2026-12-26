using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261225231006_AddArrivals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_records_customer_id_changed_at",
            schema: "payments",
            table: "records",
            columns: new[] { "customer_id", "changed_at" },
            filter: "state = 'returned' or (is_incoming and state in ('settled', 'completed'))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_records_customer_id_changed_at",
            schema: "payments",
            table: "records");
    }
}
