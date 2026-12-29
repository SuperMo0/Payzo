using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>
/// Who paid, and which account somebody has typed (#38). This release writes neither. As in <see cref="_20261229225901_LetPaymentsHaveNoRecipient"/>, it
/// gives up after three seconds.
/// </summary>
public partial class _20261229225923_SayMoreInRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("set local lock_timeout = '3s';");
        migrationBuilder.AddColumn<Guid>(
            name: "payer_id",
            schema: "payments",
            table: "records",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "to_account_ending",
            schema: "payments",
            table: "records",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "to_bank",
            schema: "payments",
            table: "records",
            type: "text",
            nullable: true);
        migrationBuilder.Sql("set local lock_timeout to default;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "payer_id",
            schema: "payments",
            table: "records");

        migrationBuilder.DropColumn(
            name: "to_account_ending",
            schema: "payments",
            table: "records");

        migrationBuilder.DropColumn(
            name: "to_bank",
            schema: "payments",
            table: "records");
    }
}
