using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>
/// Reads the rows from before <see cref="_20261229225901_LetPaymentsHaveNoRecipient"/>, so that PostgreSQL knows that the rule holds for them too. Everybody
/// goes on reading and writing meanwhile, so it needs no limit for its time.
/// </summary>
public partial class _20261229225931_CheckOldRecipients : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            alter table payments.payments validate constraint ck_payments_recipient;
            alter table payments.intents validate constraint ck_intents_recipient;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // There is no way back to "nobody has looked", and none is needed.
    }
}
