using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Admin.Migrations;

/// <inheritdoc />
public partial class _20261222173900_AddAuditRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "admin");

        migrationBuilder.CreateTable(
            name: "audit_records",
            schema: "admin",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                who = table.Column<string>(type: "text", nullable: false),
                what = table.Column<string>(type: "text", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                ledger_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                details = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_audit_records", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_ledger_entry_id",
            schema: "admin",
            table: "audit_records",
            column: "ledger_entry_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_audit_records_payment_id",
            schema: "admin",
            table: "audit_records",
            column: "payment_id");

        migrationBuilder.Sql("grant usage on schema admin to payzo_app;");
        migrationBuilder.OnlyAddRowsTo("admin.audit_records");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "audit_records",
            schema: "admin");

        migrationBuilder.Sql("drop function admin.refuse_to_change");
    }
}
