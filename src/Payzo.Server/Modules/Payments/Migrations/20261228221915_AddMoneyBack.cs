using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261228221915_AddMoneyBack : Migration
{
    /// <summary>
    /// The release before this one only told people that money had come back after the end. Nothing booked it, and nobody asks about such a payment again unless a
    /// bank speaks. So this wakes them, and both banks are asked a quarter of an hour later: by then no server from before this release is left. A second time,
    /// it finds nothing to wake.
    /// </summary>
    /// <remarks>
    /// The tables' owner sees no rows of customers, and changing that needs each table for itself for a moment. While this waits for that, everybody else waits
    /// behind it. So it gives up after half a second and leaves everything as it was. Then those payments are booked once a bank speaks about them, or with
    /// the daily reports (#55). It has to stay the last thing in this migration, because the tables are free again only at its end.
    /// </remarks>
    internal const string WakeThoseWithMoneyBack =
        """
        do $$
        declare
          patience text := current_setting('lock_timeout');
        begin
          perform set_config('lock_timeout', '500ms', true);
          alter table payments.reports no force row level security;
          if exists (select from payments.reports where reason = 'CameBackAfterTheEnd') then
            alter table payments.payments no force row level security;
            update payments.payments set told_at = now(), next_at = now() + interval '15 minutes'
            where state = 'completed' and told_at is null and id in (select payment_id from payments.reports where reason = 'CameBackAfterTheEnd');
            alter table payments.payments force row level security;
          end if;
          alter table payments.reports force row level security;
          perform set_config('lock_timeout', patience, true);
        exception when lock_not_available then
          raise warning 'Payments of which money had come back before this release are not asked about again, because the tables were in use.';
        end $$;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "money_back",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "text", nullable: false),
                reason = table.Column<string>(type: "text", nullable: true),
                back_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_money_back", x => x.id);
                table.CheckConstraint("ck_money_back_amount", "amount > 0");
                table.CheckConstraint("ck_money_back_currency", "currency = 'SYP'");
            });

        migrationBuilder.CreateIndex(
            name: "ix_money_back_customer_id_id",
            schema: "payments",
            table: "money_back",
            columns: new[] { "customer_id", "id" });

        // No foreign key to the payment, as for the records: adding one would hold up everybody who pays meanwhile.
        migrationBuilder.ShowRowsOnlyToTheirCustomer("payments.money_back");
        migrationBuilder.ShowRowsToWorker("payments.money_back");
        migrationBuilder.OnlyAddRowsTo("payments.money_back");
        migrationBuilder.Sql("grant select on payments.money_back to payzo_app, payzo_worker;");
        migrationBuilder.Sql(WakeThoseWithMoneyBack);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "money_back",
            schema: "payments");
    }
}
