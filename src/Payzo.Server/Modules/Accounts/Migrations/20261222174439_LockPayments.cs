using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261222174439_LockPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "pin_paused_until",
            schema: "accounts",
            table: "sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "pins_used_up_at",
            schema: "accounts",
            table: "sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "wrong_pins",
            schema: "accounts",
            table: "sessions",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "payments_locked_at",
            schema: "accounts",
            table: "customers",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql(
            """
            grant update (payments_locked_at) on accounts.customers to payzo_app;
            grant update (wrong_pins, pin_paused_until, pins_used_up_at) on accounts.sessions to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "pin_paused_until",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "pins_used_up_at",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "wrong_pins",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "payments_locked_at",
            schema: "accounts",
            table: "customers");
    }
}
