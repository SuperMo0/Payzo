using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Payzo.Server.Database;

#nullable disable

namespace Payzo.Server.Modules.Banks.Migrations;

/// <inheritdoc />
public partial class _20261223004025_AddReceivingAccounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Empty for the accounts that are here already, and for those that the version before this one still links while a release
        // goes out. The only name that we have for their owner comes from their first bank, and at another bank it can be somebody
        // else's. So such an account can't be used until its owner links it again.
        migrationBuilder.AddColumn<string>(
            name: "name",
            schema: "banks",
            table: "linked_accounts",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "receiving_accounts",
            schema: "banks",
            columns: table => new
            {
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_receiving_accounts", x => x.customer_id);
            });

        migrationBuilder.CreateTable(
            name: "unused_permissions",
            schema: "banks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                bank = table.Column<string>(type: "text", nullable: false),
                access = table.Column<string>(type: "text", nullable: false),
                unused_since = table.Column<DateOnly>(type: "date", nullable: false),
                tries = table.Column<short>(type: "smallint", nullable: false),
                try_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_unused_permissions", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_unused_permissions_try_at",
            schema: "banks",
            table: "unused_permissions",
            column: "try_at");

        migrationBuilder.ShowRowsOnlyToTheirCustomer("banks.receiving_accounts");

        migrationBuilder.Sql(
            """
            -- Money for the customers who are here already arrives in their first account. The owner of the tables sees their
            -- rows only without "force". This also makes links wait that somebody makes at this moment.
            alter table banks.linked_accounts no force row level security;
            alter table banks.receiving_accounts no force row level security;
            insert into banks.receiving_accounts (customer_id, account_id)
              select distinct on (customer_id) customer_id, id from banks.linked_accounts order by customer_id, id;
            alter table banks.linked_accounts force row level security;
            alter table banks.receiving_accounts force row level security;

            -- Exactly one account receives. The primary key allows a customer no second row. The first foreign key allows no
            -- account that isn't there or belongs to somebody else. The second one allows nobody with accounts to be without
            -- a row. It waits for the end of the transaction, because the two tables need each other.
            alter table banks.linked_accounts add constraint uq_linked_accounts_customer_id_id unique (customer_id, id);
            alter table banks.receiving_accounts add constraint fk_receiving_accounts_linked_accounts
              foreign key (customer_id, account_id) references banks.linked_accounts (customer_id, id);
            alter table banks.linked_accounts add constraint fk_linked_accounts_receiving_accounts
              foreign key (customer_id) references banks.receiving_accounts (customer_id) deferrable initially deferred;

            -- The first account that somebody links is the one. The database sees to that itself, so that the version of the
            -- server before this one can still link accounts while a release goes out.
            create function banks.receive_at_first_account() returns trigger language plpgsql as $$
            begin
              insert into banks.receiving_accounts (customer_id, account_id) values (new.customer_id, new.id)
              on conflict (customer_id) do nothing;
              return null;
            end;
            $$;
            create trigger receive_at_first_account after insert on banks.linked_accounts
              for each row execute function banks.receive_at_first_account();

            grant select, insert, update (account_id), delete on banks.receiving_accounts to payzo_app;
            grant update (name), delete on banks.linked_accounts to payzo_app;
            grant select, insert, update (tries, try_at), delete on banks.unused_permissions to payzo_app;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            revoke update (name), delete on banks.linked_accounts from payzo_app;
            drop trigger receive_at_first_account on banks.linked_accounts;
            drop function banks.receive_at_first_account;
            alter table banks.linked_accounts drop constraint fk_linked_accounts_receiving_accounts;
            alter table banks.receiving_accounts drop constraint fk_receiving_accounts_linked_accounts;
            alter table banks.linked_accounts drop constraint uq_linked_accounts_customer_id_id;
            """);

        migrationBuilder.DropTable(
            name: "receiving_accounts",
            schema: "banks");

        migrationBuilder.DropTable(
            name: "unused_permissions",
            schema: "banks");

        migrationBuilder.DropColumn(
            name: "name",
            schema: "banks",
            table: "linked_accounts");
    }
}
