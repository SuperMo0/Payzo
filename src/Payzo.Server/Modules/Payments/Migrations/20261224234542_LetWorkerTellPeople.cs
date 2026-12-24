using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261224234542_LetWorkerTellPeople : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The worker hears that something happened to a payment, by its id. This shows it that one payment, and of it only whom to tell.
        // What it then tells each of the two comes from their own record, in a transaction for that person.
        //
        // The table payments.events isn't used any more: events.published took its place. It stays for one release, because the servers
        // from before this one still write into it while this one goes out. The next release drops it.
        migrationBuilder.Sql(
            """
            grant usage on schema payments to payzo_worker;
            grant select (id, customer_id, recipient_id) on payments.payments to payzo_worker;
            create policy announced on payments.payments for select to payzo_worker
              using (id = (select nullif(current_setting('payzo.announced_payment', true), '')::uuid));

            grant select on payments.records to payzo_worker;
            comment on table payments.events is 'Not used any more: events.published took its place. The next release drops it.';
            """);
        migrationBuilder.ShowRowsToWorker("payments.records");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            drop policy own_rows_for_worker on payments.records;
            drop policy announced on payments.payments;
            revoke all on payments.records from payzo_worker;
            revoke select (id, customer_id, recipient_id) on payments.payments from payzo_worker;
            revoke usage on schema payments from payzo_worker;
            """);
}
