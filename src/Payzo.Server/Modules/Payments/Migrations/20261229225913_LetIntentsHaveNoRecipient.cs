using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Payzo.Server.Modules.Payments.Migrations;

/// <summary>The same for what somebody has prepared, as <see cref="_20261229225901_LetPaymentsHaveNoRecipient"/> says.</summary>
public partial class _20261229225913_LetIntentsHaveNoRecipient : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("set local lock_timeout = '3s';");
        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "intents",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "to_account_lookup",
            schema: "payments",
            table: "intents",
            type: "text",
            nullable: true);

        migrationBuilder.Sql(
            """
            alter table payments.intents add constraint ck_intents_recipient check (recipient_id is not null or to_account_lookup is not null) not valid; alter table payments.intents drop constraint ck_intents_recipient; alter table payments.intents add constraint ck_intents_recipient check (true);
            set local lock_timeout to default;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_intents_recipient",
            schema: "payments",
            table: "intents");

        migrationBuilder.DropColumn(
            name: "to_account_lookup",
            schema: "payments",
            table: "intents");

        migrationBuilder.AlterColumn<Guid>(
            name: "recipient_id",
            schema: "payments",
            table: "intents",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
