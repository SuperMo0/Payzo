using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestBank.Core.Migrations;

/// <inheritdoc />
public partial class _20261229201933_AddUntoldNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "tells_name",
            schema: "core",
            table: "behaviours",
            type: "boolean",
            nullable: false,
            defaultValue: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "tells_name",
            schema: "core",
            table: "behaviours");
    }
}
