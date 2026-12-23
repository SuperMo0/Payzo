using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestBank.Core.Migrations;

/// <inheritdoc />
public partial class _20261223055349_AddReturnsAndBehaviours : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "behaviours",
            schema: "core",
            columns: table => new
            {
                bank = table.Column<string>(type: "text", nullable: false),
                account_number = table.Column<string>(type: "text", nullable: false),
                waits_seconds = table.Column<int>(type: "integer", nullable: false),
                refuses = table.Column<string>(type: "text", nullable: true),
                gives_back_after_seconds = table.Column<int>(type: "integer", nullable: true),
                gives_back_reason = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                is_silent = table.Column<bool>(type: "boolean", nullable: false),
                says_arrived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_behaviours", x => new { x.bank, x.account_number });
                table.ForeignKey(
                    name: "fk_behaviours_accounts_bank_account_number",
                    columns: x => new { x.bank, x.account_number },
                    principalSchema: "core",
                    principalTable: "accounts",
                    principalColumns: new[] { "bank", "number" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "returns",
            schema: "core",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                withdrawal_id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                partner = table.Column<string>(type: "text", nullable: false),
                reference = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                reason = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                was_credited = table.Column<bool>(type: "boolean", nullable: false),
                booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_returns", x => x.id);
                table.CheckConstraint("ck_returns_amount", "amount > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_returns_bank_partner_reference",
            schema: "core",
            table: "returns",
            columns: new[] { "bank", "partner", "reference" });

        migrationBuilder.CreateIndex(
            name: "ix_returns_booked_at",
            schema: "core",
            table: "returns",
            column: "booked_at");

        migrationBuilder.CreateIndex(
            name: "ix_returns_never_credited",
            schema: "core",
            table: "returns",
            columns: new[] { "bank", "partner", "reference" },
            unique: true,
            filter: "not was_credited");

        // The gateway has to say what came back of the payments that it has booked, and only those can come back. Only the bank itself
        // writes here. How the bank was told to behave is none of the gateway's business.
        migrationBuilder.Sql("grant select on core.returns to test_bank_gateway;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "behaviours",
            schema: "core");

        migrationBuilder.DropTable(
            name: "returns",
            schema: "core");
    }
}
