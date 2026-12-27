using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261227192459_AddQrCodes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "qr_codes",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                made_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                seal = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_qr_codes", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_qr_codes_customer_id",
            schema: "payments",
            table: "qr_codes",
            column: "customer_id",
            unique: true);

        migrationBuilder.ShowRowsOnlyToTheirCustomer("payments.qr_codes");
        // A code never changes. A new one takes the place of the old one, which is deleted.
        migrationBuilder.Sql(
            """
            grant select, insert, delete on payments.qr_codes to payzo_app;

            -- The door for whoever scans a code: it shows the one with exactly this id, and nothing can list them (QrCodeStore).
            create policy shown_code on payments.qr_codes for select to payzo_app
              using ((select nullif(current_setting('payzo.shown_code', true), '')) is not null);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "qr_codes",
            schema: "payments");
    }
}
