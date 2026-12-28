using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261228113832_AddNews : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "look_at",
            schema: "gateway",
            table: "payment_orders",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "day_looks",
            schema: "gateway",
            columns: table => new
            {
                bank = table.Column<string>(type: "text", nullable: false),
                began = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                looked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                next_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_day_looks", x => x.bank);
            });

        migrationBuilder.CreateTable(
            name: "news",
            schema: "gateway",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                partner = table.Column<string>(type: "text", nullable: false),
                reference = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                topic = table.Column<string>(type: "text", nullable: false),
                kind = table.Column<string>(type: "text", nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
                noted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tries = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                try_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_news", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_payment_orders_look_at",
            schema: "gateway",
            table: "payment_orders",
            column: "look_at",
            filter: "look_at is not null");

        migrationBuilder.CreateIndex(
            name: "ix_news_noted_at",
            schema: "gateway",
            table: "news",
            column: "noted_at");

        migrationBuilder.CreateIndex(
            name: "ix_news_partner_reference_topic",
            schema: "gateway",
            table: "news",
            columns: new[] { "partner", "reference", "topic" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_news_partner_try_at",
            schema: "gateway",
            table: "news",
            columns: new[] { "partner", "try_at" },
            filter: "try_at is not null");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "day_looks",
            schema: "gateway");

        migrationBuilder.DropTable(
            name: "news",
            schema: "gateway");

        migrationBuilder.DropIndex(
            name: "ix_payment_orders_look_at",
            schema: "gateway",
            table: "payment_orders");

        migrationBuilder.DropColumn(
            name: "look_at",
            schema: "gateway",
            table: "payment_orders");
    }
}
