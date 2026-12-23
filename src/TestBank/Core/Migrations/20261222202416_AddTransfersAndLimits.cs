using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestBank.Core.Migrations;

/// <inheritdoc />
public partial class _20261222202416_AddTransfersAndLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_bookings_accounts_bank_to_account",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropIndex(
            name: "ix_bookings_bank_reference",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropIndex(
            name: "ix_bookings_bank_to_account",
            schema: "core",
            table: "bookings");

        migrationBuilder.AddColumn<Guid>(
            name: "arrival_id",
            schema: "core",
            table: "bookings",
            type: "uuid",
            nullable: false,
            defaultValueSql: "gen_random_uuid()"); // for the bookings that are there

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "noted_at",
            schema: "core",
            table: "bookings",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "clock_timestamp()");

        migrationBuilder.AddColumn<string>(
            name: "partner",
            schema: "core",
            table: "bookings",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "to_bank",
            schema: "core",
            table: "bookings",
            type: "text",
            nullable: true);

        // Until now, both accounts were at the same bank.
        migrationBuilder.Sql(
            """
            update core.bookings set to_bank = bank;
            alter table core.bookings alter to_bank set not null, alter arrival_id drop default, alter partner drop default;
            """);

        migrationBuilder.CreateTable(
            name: "daily_limits",
            schema: "core",
            columns: table => new
            {
                bank = table.Column<string>(type: "text", nullable: false),
                for_account = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                for_all = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_daily_limits", x => x.bank);
            });

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_noted_at",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "noted_at" });

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_partner_reference",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "partner", "reference" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_bookings_to_bank_partner_reference",
            schema: "core",
            table: "bookings",
            columns: new[] { "to_bank", "partner", "reference" });

        migrationBuilder.CreateIndex(
            name: "ix_bookings_to_bank_to_account",
            schema: "core",
            table: "bookings",
            columns: new[] { "to_bank", "to_account" });

        migrationBuilder.AddForeignKey(
            name: "fk_bookings_accounts_to_bank_to_account",
            schema: "core",
            table: "bookings",
            columns: new[] { "to_bank", "to_account" },
            principalSchema: "core",
            principalTable: "accounts",
            principalColumns: new[] { "bank", "number" },
            onDelete: ReferentialAction.Restrict);

        KeepTheGatewayToItsLimits(migrationBuilder);
    }

    /// <summary>
    /// Written by hand. The limits hold for everything that the gateway's user books, whatever its program looks like by then.
    /// So a trigger checks them, with the rights of the bank's own user, by the clock of the database. A bank without limits
    /// books nothing for its gateway.
    /// </summary>
    /// <remarks>
    /// Each booking writes to the row with its bank's limits, although nothing in it changes. So bookings at the same moment wait
    /// for each other, and each counts those before it. Only locking the row wouldn't do: a transaction in <c>repeatable
    /// read</c> waits too, and then still counts what was there when it began. Now PostgreSQL refuses that one, because
    /// somebody has written to the row since. The gateway chooses how its transactions work, so this must hold for each kind.
    /// </remarks>
    private static void KeepTheGatewayToItsLimits(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        create function core.keep_to_daily_limit() returns trigger language plpgsql security definer set search_path = '' as $$
        declare
          most core.daily_limits;
          today timestamptz := date_trunc('day', now() at time zone 'Asia/Damascus') at time zone 'Asia/Damascus';
          from_account numeric;
          from_all numeric;
        begin
          new.noted_at := clock_timestamp();
          update core.daily_limits set for_all = for_all where bank = new.bank returning * into most;
          select coalesce(sum(amount) filter (where bookings.from_account = new.from_account), 0), coalesce(sum(amount), 0) into from_account, from_all
          from core.bookings where bank = new.bank and is_from_gateway and noted_at >= today;
          if most is null or from_account + new.amount > most.for_account or from_all + new.amount > most.for_all then
            raise exception 'This is more than the bank lets its gateway move in a day.' using errcode = 'check_violation', constraint = 'daily_limit';
          end if;
          return new;
        end $$;
        revoke all on function core.keep_to_daily_limit from public;
        create trigger keep_to_daily_limit before insert on core.bookings
          for each row when (new.is_from_gateway) execute function core.keep_to_daily_limit();

        -- Money that arrives from another bank belongs to the recipient's account here.
        alter policy linked on core.bookings using (
          is_from_gateway or exists (select from core.accounts account
            where (account.bank, account.number) in ((bookings.bank, from_account), (to_bank, to_account))));
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            drop trigger keep_to_daily_limit on core.bookings;
            drop function core.keep_to_daily_limit;
            alter policy linked on core.bookings using (
              is_from_gateway or exists (select from core.accounts account where account.bank = bookings.bank and account.number in (from_account, to_account)));
            """);
        migrationBuilder.DropForeignKey(
            name: "fk_bookings_accounts_to_bank_to_account",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropTable(
            name: "daily_limits",
            schema: "core");

        migrationBuilder.DropIndex(
            name: "ix_bookings_bank_noted_at",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropIndex(
            name: "ix_bookings_bank_partner_reference",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropIndex(
            name: "ix_bookings_to_bank_partner_reference",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropIndex(
            name: "ix_bookings_to_bank_to_account",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropColumn(
            name: "arrival_id",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropColumn(
            name: "noted_at",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropColumn(
            name: "partner",
            schema: "core",
            table: "bookings");

        migrationBuilder.DropColumn(
            name: "to_bank",
            schema: "core",
            table: "bookings");

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_reference",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "reference" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_to_account",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "to_account" });

        migrationBuilder.AddForeignKey(
            name: "fk_bookings_accounts_bank_to_account",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "to_account" },
            principalSchema: "core",
            principalTable: "accounts",
            principalColumns: new[] { "bank", "number" },
            onDelete: ReferentialAction.Restrict);
    }
}
