using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Notifications.Migrations;

/// <inheritdoc />
public partial class _20261224235119_AddPhonesAndNotices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "notifications");

        migrationBuilder.CreateTable(
            name: "choices",
            schema: "notifications",
            columns: table => new
            {
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                language = table.Column<string>(type: "text", nullable: false, defaultValue: "ar"),
                money_received = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                money_returned = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_choices", x => x.customer_id);
                table.CheckConstraint("ck_choices_language", "language in ('ar', 'en')");
            });

        migrationBuilder.CreateTable(
            name: "notices",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                step = table.Column<string>(type: "text", nullable: false),
                made_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notices", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "phone_addresses",
            schema: "notifications",
            columns: table => new
            {
                address_hash = table.Column<string>(type: "text", nullable: false),
                phone_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_phone_addresses", x => x.address_hash);
            });

        migrationBuilder.CreateTable(
            name: "phones",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                address_hash = table.Column<string>(type: "text", nullable: false),
                subscription = table.Column<string>(type: "text", nullable: false),
                made_for = table.Column<string>(type: "text", nullable: false),
                added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_phones", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "messages",
            schema: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                notice_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                phone_id = table.Column<Guid>(type: "uuid", nullable: false),
                tries = table.Column<int>(type: "integer", nullable: false),
                not_before = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                dropped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_messages", x => x.id);
                table.ForeignKey(
                    name: "fk_messages_notices_notice_id",
                    column: x => x.notice_id,
                    principalSchema: "notifications",
                    principalTable: "notices",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_messages_customer_id",
            schema: "notifications",
            table: "messages",
            column: "customer_id");

        migrationBuilder.CreateIndex(
            name: "ix_messages_notice_id",
            schema: "notifications",
            table: "messages",
            column: "notice_id");

        migrationBuilder.CreateIndex(
            name: "ix_notices_customer_id_payment_id_step",
            schema: "notifications",
            table: "notices",
            columns: new[] { "customer_id", "payment_id", "step" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_phone_addresses_phone_id",
            schema: "notifications",
            table: "phone_addresses",
            column: "phone_id");

        migrationBuilder.CreateIndex(
            name: "ix_phones_customer_id",
            schema: "notifications",
            table: "phones",
            column: "customer_id");

        foreach (var table in (string[])["choices", "phones", "notices", "messages"])
        {
            migrationBuilder.ShowRowsOnlyToTheirCustomer($"notifications.{table}");
            migrationBuilder.ShowRowsToWorker($"notifications.{table}");
        }

        // The servers keep what people choose, and the worker reads it. What people were told, only the worker knows. The words
        // themselves aren't in here.
        migrationBuilder.Sql(
            """
            grant usage on schema notifications to payzo_app, payzo_worker;
            grant select, insert, update (language, money_received, money_returned) on notifications.choices to payzo_app;
            grant select on notifications.choices to payzo_worker;
            grant select, insert, update (address_hash, subscription, made_for), delete on notifications.phones to payzo_app;
            grant select, delete on notifications.phones to payzo_worker;
            grant select, insert, update (phone_id), delete on notifications.phone_addresses to payzo_app;
            grant select, delete on notifications.phone_addresses to payzo_worker;
            grant select, insert, delete on notifications.notices to payzo_worker;
            grant select, insert, update (tries, not_before, sent_at, dropped_at) on notifications.messages to payzo_worker;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "choices",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "messages",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "phone_addresses",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "phones",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "notices",
            schema: "notifications");
    }
}
