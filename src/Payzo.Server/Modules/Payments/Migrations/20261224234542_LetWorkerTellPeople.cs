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
        migrationBuilder.Sql(
            """
            grant usage on schema payments to payzo_worker;
            grant select (id, customer_id, recipient_id) on payments.payments to payzo_worker;
            create policy announced on payments.payments for select to payzo_worker
              using (id = (select nullif(current_setting('payzo.announced_payment', true), '')::uuid));

            grant select on payments.records to payzo_worker;
            """);
        migrationBuilder.ShowRowsToWorker("payments.records");

        // The table payments.events isn't used any more: events.published took its place. But while this release goes out, the servers from
        // before it still take care of payments, and they write only here. So whatever they write goes there too, in the same transaction
        // and as CAP would write it, and people are told. The next release drops the table together with this.
        // events.published is there by now: Program adds Events before the modules, and their migrations run in that order.
        migrationBuilder.Sql(
            """
            create function payments.pass_event_on() returns trigger language plpgsql set search_path = '' as $$
            declare
              -- CAP numbers its events. Fifteen of the hexadecimal digits of a hash are 60 bits, which always make a positive number.
              number bigint := ('x' || substr(md5(new.id::text), 1, 15))::bit(60)::bigint;
            begin
              insert into events.published ("Id", "Version", "Name", "Content", "Retries", "Added", "StatusName")
              values (number, 'v1', 'payments.stepped', json_build_object(
                'Headers', json_build_object(
                  'cap-msg-id', number::text, 'cap-corr-id', number::text, 'cap-corr-seq', '0', 'cap-msg-name', 'payments.stepped',
                  'cap-msg-type', 'PaymentStepped', 'cap-senttime', to_char(localtimestamp, 'MM/DD/YYYY HH24:MI:SS')),
                'Value', json_build_object('PaymentId', new.payment_id, 'Step', replace(new.kind, 'payment.', '')))::text, 0, localtimestamp, 'Scheduled');
              return null;
            end $$;
            create trigger pass_event_on after insert on payments.events for each row execute function payments.pass_event_on();
            comment on table payments.events is 'Only for servers from before events.published. The next release drops it.';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            drop trigger pass_event_on on payments.events;
            drop function payments.pass_event_on;
            comment on table payments.events is null;
            drop policy own_rows_for_worker on payments.records;
            drop policy announced on payments.payments;
            revoke all on payments.records from payzo_worker;
            revoke select (id, customer_id, recipient_id) on payments.payments from payzo_worker;
            revoke usage on schema payments from payzo_worker;
            """);
}
