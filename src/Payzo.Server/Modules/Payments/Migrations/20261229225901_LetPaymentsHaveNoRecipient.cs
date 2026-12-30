using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>
/// A payment can go to the number of an account that somebody has typed (#38), and then perhaps to nobody on Payzo. This release writes none. The change needs
/// the table for itself for a moment, and gives up after three seconds, as <see cref="_20261229093435_AddSignedApproval"/> does and says why.
/// </summary>
/// <remarks>
/// Intents and records have migrations of their own, because each migration is one transaction. The servers take these tables in different orders. If one
/// transaction held the first table and waited for the next, a server could hold that one and wait for the first, and PostgreSQL would end one of the two.
/// The new rule isn't checked against the rows that are there, because that would read the whole table while everybody waits. None of them can break it:
/// until now, each had a recipient. <see cref="_20261229225931_CheckOldRecipients"/> looks at them, and nobody waits for that.
/// </remarks>
public partial class _20261229225901_LetPaymentsHaveNoRecipient : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("set local lock_timeout = '3s';");
        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "to_account_lookup",
            schema: "payments",
            table: "payments",
            type: "text",
            nullable: true);

        migrationBuilder.Sql(
            """
            alter table payments.payments add constraint ck_payments_recipient check (recipient_id is not null or to_account_lookup is not null) not valid;
            set local lock_timeout to default;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_payments_recipient",
            schema: "payments",
            table: "payments");

        migrationBuilder.DropColumn(
            name: "to_account_lookup",
            schema: "payments",
            table: "payments");

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
