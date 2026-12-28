using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestBank.Core.Migrations;

/// <inheritdoc />
public partial class _20261228113911_AddMessageTrouble : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "messages",
            schema: "core",
            table: "behaviours",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "messages",
            schema: "core",
            table: "behaviours");
    }
}
