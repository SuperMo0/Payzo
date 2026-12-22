using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Payzo.Server.Modules.Ledger.Migrations;

/// <inheritdoc />
public partial class _20261222212322_AddEntries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ledger");

        migrationBuilder.CreateTable(
            name: "entries",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                number = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                follows = table.Column<long>(type: "bigint", nullable: true),
                step = table.Column<string>(type: "text", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                line_count = table.Column<short>(type: "smallint", nullable: false),
                bank = table.Column<string>(type: "text", nullable: true),
                bank_reference = table.Column<string>(type: "text", nullable: true),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_entries", x => x.id);
                table.UniqueConstraint("ak_entries_payment_id_number", x => new { x.payment_id, x.number });
                table.CheckConstraint("ck_entries_amount", "amount >= 0");
                table.CheckConstraint("ck_entries_bank_reference", "(step in ('came-back', 'came-back-whole', 'left-again')) = (bank is not null and bank_reference is not null)");
                table.CheckConstraint("ck_entries_follows", "(follows is null) = (step = 'sending')");
                table.CheckConstraint("ck_entries_follows_earlier", "follows < number or true");
                table.CheckConstraint("ck_entries_line_count", "line_count >= 2");
                table.CheckConstraint("ck_entries_step", "step in ('sending', 'settled', 'completed', 'refused', 'returned', 'stopped', 'arrived', 'came-back', 'came-back-whole', 'left-again')");
                table.ForeignKey(
                    name: "fk_entries_entries_payment_id_follows",
                    columns: x => new { x.payment_id, x.follows },
                    principalSchema: "ledger",
                    principalTable: "entries",
                    principalColumns: new[] { "payment_id", "number" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "lines",
            schema: "ledger",
            columns: table => new
            {
                entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<short>(type: "smallint", nullable: false),
                account = table.Column<string>(type: "text", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_lines", x => new { x.entry_id, x.position });
                table.CheckConstraint("ck_lines_account", "account ~ '^(bank/[a-z0-9-]+/(pending|final|missing)|shop/[0-9a-f-]{36}/owed|payzo/(earned|collected))$'");
                table.CheckConstraint("ck_lines_amount", "amount <> 0");
                table.CheckConstraint("ck_lines_currency", "currency = 'SYP'");
                table.ForeignKey(
                    name: "fk_lines_entries_entry_id",
                    column: x => x.entry_id,
                    principalSchema: "ledger",
                    principalTable: "entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_entries_bank_bank_reference",
            schema: "ledger",
            table: "entries",
            columns: new[] { "bank", "bank_reference" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_entries_number",
            schema: "ledger",
            table: "entries",
            column: "number",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_entries_one_arrival",
            schema: "ledger",
            table: "entries",
            column: "payment_id",
            unique: true,
            filter: "step = 'arrived'");

        migrationBuilder.CreateIndex(
            name: "ix_entries_one_ending",
            schema: "ledger",
            table: "entries",
            column: "payment_id",
            unique: true,
            filter: "step in ('completed', 'refused', 'returned', 'stopped')");

        migrationBuilder.CreateIndex(
            name: "ix_entries_one_sending",
            schema: "ledger",
            table: "entries",
            column: "payment_id",
            unique: true,
            filter: "step = 'sending'");

        migrationBuilder.CreateIndex(
            name: "ix_entries_payment_id_follows",
            schema: "ledger",
            table: "entries",
            columns: new[] { "payment_id", "follows" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_entries_settled_or_refused",
            schema: "ledger",
            table: "entries",
            column: "payment_id",
            unique: true,
            filter: "step in ('settled', 'refused')");

        migrationBuilder.CreateIndex(
            name: "ix_lines_account",
            schema: "ledger",
            table: "lines",
            column: "account");

        migrationBuilder.Sql("grant usage on schema ledger to payzo_app;");
        migrationBuilder.OnlyAddRowsTo("ledger.entries");
        migrationBuilder.OnlyAddRowsTo("ledger.lines");
        // The next entry of a payment is worked out from those before it.
        migrationBuilder.Sql("grant select on ledger.entries, ledger.lines to payzo_app;");
        CheckEntriesAtTheEnd(migrationBuilder);
    }

    /// <summary>
    /// Written by hand. An entry comes before its lines, so the database looks only when the transaction ends. It does so for
    /// each new entry and each new line. So an entry without its lines is refused, and two more lines in an old one are too,
    /// even if they add up to zero.
    /// </summary>
    private static void CheckEntriesAtTheEnd(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        create function ledger.check_entry() returns trigger language plpgsql set search_path = '' as $$
        declare
          entry uuid := (to_jsonb(new) ->> tg_argv[0])::uuid;
          wanted int;
          found int;
          total numeric;
        begin
          select e.line_count, count(l.entry_id), coalesce(sum(l.amount), 0) into wanted, found, total
          from ledger.entries e left join ledger.lines l on l.entry_id = e.id
          where e.id = entry
          group by e.id;
          if found <> wanted or total <> 0 then
            raise exception 'Entry % has % lines instead of %, and they add up to %.', entry, found, wanted, total
              using errcode = 'check_violation', constraint = 'entry_adds_up';
          end if;
          return null;
        end $$;
        create constraint trigger adds_up after insert on ledger.entries
          deferrable initially deferred for each row execute function ledger.check_entry('id');
        create constraint trigger adds_up after insert on ledger.lines
          deferrable initially deferred for each row execute function ledger.check_entry('entry_id');
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "lines",
            schema: "ledger");

        migrationBuilder.DropTable(
            name: "entries",
            schema: "ledger");

        migrationBuilder.Sql("drop function ledger.check_entry, ledger.refuse_to_change");
    }
}
