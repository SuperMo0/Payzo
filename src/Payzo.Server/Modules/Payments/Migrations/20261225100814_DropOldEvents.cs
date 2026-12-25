using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <inheritdoc />
public partial class _20261225100814_DropOldEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // Its trigger and the server's right to write there go with it. events.published has taken its place, and no release runs anywhere
        // that would still write here.
        migrationBuilder.Sql(
            """
            drop table payments.events;
            drop function payments.pass_event_on;
            """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        // Empty, and with a trigger that does nothing: the migration before this one takes both away on its own way back.
        migrationBuilder.Sql(
            """
            create table payments.events (id uuid not null constraint pk_events primary key, kind text not null, payment_id uuid not null, at timestamptz not null);
            create index ix_events_payment_id on payments.events (payment_id);
            grant insert on payments.events to payzo_app;
            create function payments.pass_event_on() returns trigger language plpgsql set search_path = '' as $$ begin return null; end $$;
            create trigger pass_event_on after insert on payments.events for each row execute function payments.pass_event_on();
            """);
}
