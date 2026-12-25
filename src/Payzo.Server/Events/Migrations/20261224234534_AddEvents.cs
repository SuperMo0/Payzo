using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Events.Migrations;

/// <inheritdoc />
public partial class _20261224234534_AddEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "events");

        migrationBuilder.CreateTable(
            name: "published",
            schema: "events",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false),
                Version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Content = table.Column<string>(type: "text", nullable: true),
                Retries = table.Column<int>(type: "integer", nullable: false),
                Added = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                StatusName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_published", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "received",
            schema: "events",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false),
                Group = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Content = table.Column<string>(type: "text", nullable: true),
                Retries = table.Column<int>(type: "integer", nullable: false),
                Added = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                StatusName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_received", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_published_expires_at",
            schema: "events",
            table: "published",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "ix_published_waiting",
            schema: "events",
            table: "published",
            column: "Added",
            filter: "\"StatusName\" in ('Failed', 'Scheduled', 'SetAside')");

        migrationBuilder.CreateIndex(
            name: "ix_received_expires_at",
            schema: "events",
            table: "received",
            column: "ExpiresAt");

        migrationBuilder.CreateIndex(
            name: "ix_received_waiting",
            schema: "events",
            table: "received",
            column: "Added",
            filter: "\"StatusName\" in ('Failed', 'Scheduled', 'SetAside')");

        // A server only adds events, and can't read them again. The worker publishes them, notes what became of each and deletes old
        // ones. CAP writes the whole content again for that, because what went wrong stands in there too.
        migrationBuilder.Sql(
            """
            grant usage on schema events to payzo_app, payzo_worker;
            grant insert on events.published to payzo_app;
            grant select, update ("Content", "Retries", "ExpiresAt", "StatusName"), delete on events.published to payzo_worker;
            grant select, insert, update ("Content", "Retries", "ExpiresAt", "StatusName"), delete on events.received to payzo_worker;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "published",
            schema: "events");

        migrationBuilder.DropTable(
            name: "received",
            schema: "events");
    }
}
