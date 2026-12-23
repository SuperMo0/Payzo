using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Accounts.Migrations;

/// <inheritdoc />
public partial class _20261223020145_LimitWrongPinsOnOnePhone : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "wrong_pins_lately",
            schema: "accounts",
            table: "sessions",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "wrong_pins_since",
            schema: "accounts",
            table: "sessions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.Sql("grant update (wrong_pins_lately, wrong_pins_since) on accounts.sessions to payzo_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "wrong_pins_lately",
            schema: "accounts",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "wrong_pins_since",
            schema: "accounts",
            table: "sessions");
    }
}
