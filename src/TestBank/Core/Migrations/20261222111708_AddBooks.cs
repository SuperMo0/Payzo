using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TestBank.Core.Migrations;

/// <inheritdoc />
public partial class _20261222111708_AddBooks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "core");

        migrationBuilder.CreateTable(
            name: "people",
            schema: "core",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                phone_number = table.Column<string>(type: "text", nullable: false),
                born_on = table.Column<DateOnly>(type: "date", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_people", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounts",
            schema: "core",
            columns: table => new
            {
                bank = table.Column<string>(type: "text", nullable: false),
                number = table.Column<string>(type: "text", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: true),
                opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounts", x => new { x.bank, x.number });
                table.ForeignKey(
                    name: "fk_accounts_people_person_id",
                    column: x => x.person_id,
                    principalSchema: "core",
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "bookings",
            schema: "core",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                reference = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                from_account = table.Column<string>(type: "text", nullable: false),
                to_account = table.Column<string>(type: "text", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                is_from_gateway = table.Column<bool>(type: "boolean", nullable: false),
                booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bookings", x => x.id);
                table.CheckConstraint("ck_bookings_amount", "amount > 0");
                table.ForeignKey(
                    name: "fk_bookings_accounts_bank_from_account",
                    columns: x => new { x.bank, x.from_account },
                    principalSchema: "core",
                    principalTable: "accounts",
                    principalColumns: new[] { "bank", "number" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_bookings_accounts_bank_to_account",
                    columns: x => new { x.bank, x.to_account },
                    principalSchema: "core",
                    principalTable: "accounts",
                    principalColumns: new[] { "bank", "number" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "links",
            schema: "core",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                account_number = table.Column<string>(type: "text", nullable: false),
                made_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_links", x => x.id);
                table.ForeignKey(
                    name: "fk_links_accounts_bank_account_number",
                    columns: x => new { x.bank, x.account_number },
                    principalSchema: "core",
                    principalTable: "accounts",
                    principalColumns: new[] { "bank", "number" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_accounts_person_id",
            schema: "core",
            table: "accounts",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_booked_at",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "booked_at" });

        migrationBuilder.CreateIndex(
            name: "ix_bookings_bank_from_account",
            schema: "core",
            table: "bookings",
            columns: new[] { "bank", "from_account" });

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

        migrationBuilder.CreateIndex(
            name: "ix_links_bank_account_number",
            schema: "core",
            table: "links",
            columns: new[] { "bank", "account_number" });

        migrationBuilder.CreateIndex(
            name: "ix_people_bank_phone_number",
            schema: "core",
            table: "people",
            columns: new[] { "bank", "phone_number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_people_phone_number",
            schema: "core",
            table: "people",
            column: "phone_number");

        LetTheGatewayIn(migrationBuilder);
    }

    /// <summary>
    /// Written by hand. The gateway's user sees only what belongs to an account with a link, can end links but not make
    /// any, and books only from a linked account. The bank's own user owns the tables, so none of this holds for it.
    /// </summary>
    private static void LetTheGatewayIn(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        grant usage on schema core to test_bank_gateway;
        grant select, delete on core.links to test_bank_gateway;
        grant select on core.accounts, core.people to test_bank_gateway;
        grant select, insert on core.bookings to test_bank_gateway;

        -- What somebody agreed to counts for a year, and they agree a few minutes after they chose the account. So an older
        -- link is of no use to anybody but a thief.
        alter table core.links enable row level security;
        create policy not_too_old on core.links to test_bank_gateway using (made_at > now() - interval '1 year 1 day');

        alter table core.accounts enable row level security;
        create policy linked on core.accounts for select to test_bank_gateway using (
          exists (select from core.links link where link.bank = accounts.bank and link.account_number = accounts.number));

        alter table core.people enable row level security;
        create policy linked on core.people for select to test_bank_gateway using (
          exists (select from core.accounts account where account.person_id = people.id));

        alter table core.bookings enable row level security;
        -- Its own bookings it sees for good, because somebody may ask about a payment after the link has ended.
        create policy linked on core.bookings for select to test_bank_gateway using (
          is_from_gateway or exists (select from core.accounts account where account.bank = bookings.bank and account.number in (from_account, to_account)));
        create policy from_linked on core.bookings for insert to test_bank_gateway with check (
          is_from_gateway and exists (select from core.accounts account where account.bank = bookings.bank and account.number = from_account));

        -- A payer sees whose account a number is, also without a link. The gateway gets this one answer and no more.
        create function core.name_of(in_bank text, in_number text) returns text
          language sql stable security definer set search_path = '' as $$
            select person.name
            from core.accounts account
            join core.people person on person.id = account.person_id
            where account.bank = in_bank and account.number = in_number
          $$;
        revoke all on function core.name_of from public;
        grant execute on function core.name_of to test_bank_gateway;
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "bookings",
            schema: "core");

        migrationBuilder.DropTable(
            name: "links",
            schema: "core");

        migrationBuilder.DropTable(
            name: "accounts",
            schema: "core");

        migrationBuilder.DropTable(
            name: "people",
            schema: "core");
    }
}
