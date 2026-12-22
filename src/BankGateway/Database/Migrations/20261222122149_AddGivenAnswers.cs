using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankGateway.Database.Migrations;

/// <inheritdoc />
public partial class _20261222122149_AddGivenAnswers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "given_answers",
            schema: "gateway",
            columns: table => new
            {
                partner = table.Column<string>(type: "text", nullable: false),
                question_id = table.Column<string>(type: "text", nullable: false),
                fingerprint = table.Column<byte[]>(type: "bytea", nullable: false),
                answer = table.Column<string>(type: "text", nullable: false),
                forget_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_given_answers", x => new { x.partner, x.question_id });
            });

        // The keys until now were for cookies that last minutes, and nobody signed them (SealedKeys). The command that runs
        // this makes the first one that lasts right afterwards.
        migrationBuilder.Sql("delete from gateway.data_protection_keys");

        migrationBuilder.CreateIndex(
            name: "ix_given_answers_forget_at",
            schema: "gateway",
            table: "given_answers",
            column: "forget_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "given_answers",
            schema: "gateway");
    }
}
