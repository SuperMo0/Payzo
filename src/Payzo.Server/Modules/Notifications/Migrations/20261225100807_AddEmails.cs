using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Notifications.Migrations;

/// <inheritdoc />
public partial class _20261225100807_AddEmails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // This renames a column in one go, which only works because no release runs anywhere yet: a worker from before this couldn't write a
        // notice any more. From the first release on, a migration never does that (docs/agents/engineering.md).
        migrationBuilder.DropIndex(
            name: "ix_notices_customer_id_payment_id_step",
            schema: "notifications",
            table: "notices");

        migrationBuilder.RenameColumn(
            name: "payment_id",
            schema: "notifications",
            table: "notices",
            newName: "about_id");

        migrationBuilder.AddColumn<string>(
            name: "channel",
            schema: "notifications",
            table: "notices",
            type: "text",
            nullable: false,
            defaultValue: "Phone"); // so far there were no others
        migrationBuilder.Sql("alter table notifications.notices alter column channel drop default;");

        migrationBuilder.AlterColumn<Guid>(
            name: "phone_id",
            schema: "notifications",
            table: "messages",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.CreateTable(
            name: "emails",
            schema: "notifications",
            columns: table => new
            {
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                address = table.Column<string>(type: "text", nullable: false),
                gets_receipts = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                refused_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_emails", x => x.customer_id);
            });

        migrationBuilder.CreateTable(
            name: "new_emails",
            schema: "notifications",
            columns: table => new
            {
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                address = table.Column<string>(type: "text", nullable: false),
                code_id = table.Column<Guid>(type: "uuid", nullable: false),
                asked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                state = table.Column<string>(type: "text", nullable: false),
                code_hash = table.Column<string>(type: "text", nullable: true),
                code_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tries = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_new_emails", x => x.customer_id);
                table.CheckConstraint("ck_new_emails_state", "state in ('Waiting', 'Sent', 'Failed', 'Refused')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_notices_customer_id_about_id_step_channel",
            schema: "notifications",
            table: "notices",
            columns: new[] { "customer_id", "about_id", "step", "channel" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_notices_channel",
            schema: "notifications",
            table: "notices",
            sql: "channel in ('Phone', 'Email')");

        foreach (var table in (string[])["emails", "new_emails"])
        {
            migrationBuilder.ShowRowsOnlyToTheirCustomer($"notifications.{table}");
            migrationBuilder.ShowRowsToWorker($"notifications.{table}");
        }

        // The servers keep the addresses and check the codes. The worker makes the codes, and notes what the provider said about an address. It can
        // confirm none and change none.
        // The last policy is for forgetting an address that nobody has confirmed within a day, whoever it belongs to. It is only for deleting:
        // the worker can't see any of them, and learns only how many it has deleted.
        migrationBuilder.Sql(
            """
            grant select, insert, update (address, gets_receipts, confirmed_at, refused_at), delete on notifications.emails to payzo_app;
            grant select, update (refused_at) on notifications.emails to payzo_worker;
            grant select, insert, update (address, code_id, asked_at, state, code_hash, code_ends_at, tries), delete on notifications.new_emails to payzo_app;
            grant select, update (state, code_hash, code_ends_at), delete on notifications.new_emails to payzo_worker;
            create policy unconfirmed_for_a_day on notifications.new_emails for delete to payzo_worker using (asked_at < now() - interval '1 day');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Notices about emails, with their messages, have no place in the old tables. The owner sees them only like this.
        migrationBuilder.Sql(
            """
            alter table notifications.notices no force row level security;
            delete from notifications.notices where channel = 'Email';
            alter table notifications.notices force row level security;
            """);

        migrationBuilder.DropTable(
            name: "emails",
            schema: "notifications");

        migrationBuilder.DropTable(
            name: "new_emails",
            schema: "notifications");

        migrationBuilder.DropIndex(
            name: "ix_notices_customer_id_about_id_step_channel",
            schema: "notifications",
            table: "notices");

        migrationBuilder.DropCheckConstraint(
            name: "ck_notices_channel",
            schema: "notifications",
            table: "notices");

        migrationBuilder.DropColumn(
            name: "channel",
            schema: "notifications",
            table: "notices");

        migrationBuilder.RenameColumn(
            name: "about_id",
            schema: "notifications",
            table: "notices",
            newName: "payment_id");

        migrationBuilder.AlterColumn<Guid>(
            name: "phone_id",
            schema: "notifications",
            table: "messages",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_notices_customer_id_payment_id_step",
            schema: "notifications",
            table: "notices",
            columns: new[] { "customer_id", "payment_id", "step" },
            unique: true);
    }
}
