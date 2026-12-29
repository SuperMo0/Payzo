using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Modules.Payments.QrCodes;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests;

/// <summary>
/// The database itself shows a request only the rows of the customer it is for. So a query that forgot its
/// filter gives nobody else's data away.
/// </summary>
public sealed class RowLevelSecurityTests(PayzoServer server)
{
    /// <summary>
    /// Tables that hold nothing of any customer, so everybody may see all their rows. A table that isn't here
    /// needs <see cref="RowLevelSecurity.ShowRowsOnlyToTheirCustomer"/> in the migration that creates it.
    /// </summary>
    private static readonly string[] HoldNothingOfCustomers =
    [
        "accounts.welcome_messages", "accounts.__ef_migrations_history", "banks.__ef_migrations_history",
        "accounts.sent_messages", // what became of each code, with a masked number and no customer
        "banks.unused_permissions", // encrypted, and nobody's any more: it doesn't say whose it was
        "banks.kept_messages", // encrypted for a key that no server has, and the server reads only a sender, a number and a hash
        "banks.seen_keys", // the public keys of banks
        "admin.audit_records", "admin.__ef_migrations_history", // ids, amounts and reasons, for staff and for whoever checks the books
        "ledger.entries", "ledger.lines", "ledger.__ef_migrations_history", // which banks, never which person
        "events.published", "events.received", "events.__ef_migrations_history", // that something happened to a payment, and not whose it is, or that a customer adds an email address, and not which one
        "payments.__ef_migrations_history",
        "notifications.phone_addresses", "notifications.__ef_migrations_history", // which phone has an address now, as a hash, and not whose phone it is
        "security.data_protection_keys", "security.__ef_migrations_history",
    ];

    /// <summary>
    /// Every other way to see a row, and who has it. Think hard before adding one. The worker's own ways are as narrow as those of the
    /// servers: <see cref="RowLevelSecurity.ShowRowsToWorker"/>, and one payment whose id it knows.
    /// </summary>
    private static readonly string[] OtherDoors =
    [
        "accounts.customers: sign_in (SELECT) payzo_app",
        "accounts.sessions: own_rows_for_worker (ALL) payzo_worker",
        "accounts.sessions: session_key (SELECT) payzo_app",
        "notifications.choices: own_rows_for_worker (ALL) payzo_worker",
        "notifications.emails: own_rows_for_worker (ALL) payzo_worker",
        "notifications.messages: own_rows_for_worker (ALL) payzo_worker",
        "notifications.new_emails: own_rows_for_worker (ALL) payzo_worker",
        "notifications.new_emails: unconfirmed_for_a_day (DELETE) payzo_worker",
        "notifications.notices: own_rows_for_worker (ALL) payzo_worker",
        "notifications.phones: own_rows_for_worker (ALL) payzo_worker",
        "payments.money_back: own_rows_for_worker (ALL) payzo_worker",
        "payments.payments: announced (SELECT) payzo_worker",
        "payments.payments: by_reference (SELECT) payzo_app",
        "payments.payments: unfinished (SELECT) payzo_app",
        "payments.qr_codes: shown_code (SELECT) payzo_app",
        "payments.records: own_rows_for_worker (ALL) payzo_worker",
    ];

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queries_without_a_filter_show_only_the_rows_of_the_current_customer()
    {
        await using var copy = server.Start(settings: ("ConnectionStrings:Payzo", $"{server.AppDatabase};Maximum Pool Size=4"));
        var customers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => NewCustomerAsync()));

        // Far more requests than connections, so each connection serves one customer after another.
        await Parallel.ForEachAsync(Enumerable.Range(0, 400), new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, _) =>
        {
            var id = customers[i % customers.Length];
            await using var scope = copy.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
            var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync(Cancelled);

            Assert.Equal([id], await database.Customers.Select(customer => customer.Id).ToListAsync(Cancelled));
            Assert.Equal([id], await database.Sessions.Select(session => session.CustomerId).ToListAsync(Cancelled));
        });
    }

    [Fact]
    public async Task Requests_at_the_same_moment_each_get_their_own_customer()
    {
        await using var copy = server.Start(settings: ("ConnectionStrings:Payzo", $"{server.AppDatabase};Maximum Pool Size=4"));
        var phones = new List<(Browser Browser, string Number)>();
        for (var i = 0; i < 6; i++)
        {
            var browser = new Browser(copy.Http);
            phones.Add((browser, await browser.SignUpWithNewNumberAsync()));
        }

        await Parallel.ForEachAsync(Enumerable.Range(0, 300), new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, _) =>
        {
            var (browser, number) = phones[i % phones.Count];
            var me = await browser.GetAsync("/me"); // its query has no filter
            Assert.Equal((HttpStatusCode.OK, number[^3..]), (me.Status, me.Body.GetProperty("phone").GetString()![^3..]));
        });
    }

    [Fact]
    public async Task Without_a_customer_there_are_no_rows_also_on_a_connection_that_just_had_one()
    {
        var id = await NewCustomerAsync();
        // Usually Npgsql also clears a connection before it is used again. Our side must hold without that.
        await using var copy = server.Start(settings: (
            "ConnectionStrings:Payzo", $"{server.AppDatabase};Maximum Pool Size=1;No Reset On Close=true"));

        foreach (var commit in (bool[])[true, false])
        {
            Assert.Equal((1, 1), await CountAsync(copy, id, commit));
            Assert.Equal((0, 0), await CountAsync(copy, customer: null, commit));
        }
    }

    [Fact]
    public async Task A_query_outside_a_transaction_is_refused()
    {
        await using var scope = server.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(await NewCustomerAsync());
        var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => database.Customers.ToListAsync(Cancelled));

        Assert.StartsWith("Start a transaction first", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_customer_can_neither_change_nor_add_rows_of_somebody_else()
    {
        var mine = await NewCustomerAsync();
        var theirs = await NewCustomerAsync();
        await using var connection = await OpenAsync(server.AppDatabase);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        await RunAsync(connection, $"select set_config('payzo.customer_id', '{mine}', true)");

        Assert.Equal(0, await RunAsync(connection, $"update accounts.sessions set last_used_at = now() where customer_id = '{theirs}'"));
        Assert.Equal(0, await RunAsync(connection, $"delete from accounts.sessions where customer_id = '{theirs}'"));
        Assert.Equal(1, await RunAsync(connection, "update accounts.sessions set last_used_at = now()"));
        var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(
            connection, $"insert into accounts.sessions values (gen_random_uuid(), 'hash', 'ticket', '{theirs}', now(), now())"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task The_door_for_signing_in_shows_one_row_and_lets_nobody_change_it()
    {
        var id = await NewCustomerAsync();
        await NewCustomerAsync();
        var lookup = await server.AskAsync($"select phone_lookup from accounts.customers where id = '{id}'");
        await using var connection = await OpenAsync(server.AppDatabase);
        await using (await connection.BeginTransactionAsync(Cancelled))
        {
            await RunAsync(connection, $"select set_config('payzo.phone_lookup', '{lookup}', true)");

            Assert.Equal(id.ToString(), await AskAsync(connection, "select string_agg(id::text, ',') from accounts.customers"));
            Assert.Equal("0", await AskAsync(connection, "select count(*) from accounts.sessions"));
            Assert.Equal(0, await RunAsync(connection, "update accounts.customers set wrong_pins = 0"));
        }

        Assert.Equal("0", await AskAsync(connection, "select count(*) from accounts.customers"));
    }

    [Fact]
    public async Task The_door_for_a_cookie_shows_one_session_and_lets_nobody_change_it()
    {
        var id = await NewCustomerAsync();
        await NewCustomerAsync();
        var hash = await server.AskAsync($"select key_hash from accounts.sessions where customer_id = '{id}'");
        await using var connection = await OpenAsync(server.AppDatabase);
        await using (await connection.BeginTransactionAsync(Cancelled))
        {
            await RunAsync(connection, $"select set_config('payzo.session_key_hash', '{hash}', true)");

            Assert.Equal(id.ToString(), await AskAsync(connection, "select string_agg(customer_id::text, ',') from accounts.sessions"));
            Assert.Equal("0", await AskAsync(connection, "select count(*) from accounts.customers"));
            Assert.Equal(0, await RunAsync(connection, "update accounts.sessions set last_used_at = now()"));
            Assert.Equal(0, await RunAsync(connection, "delete from accounts.sessions"));

            await RunAsync(connection, $"select set_config('payzo.session_key_hash', '{hash[..^1]}', true)");
            Assert.Equal("0", await AskAsync(connection, "select count(*) from accounts.sessions"));
        }

        Assert.Equal("0", await AskAsync(connection, "select count(*) from accounts.sessions"));
    }

    /// <summary>Whoever takes care of payments has to find those of all customers. They see only what has no ending yet, and change nothing.</summary>
    [Fact]
    public async Task The_door_for_unfinished_payments_shows_only_those_and_lets_nobody_change_them()
    {
        const string name = "payzo_door";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var (open, over, told) = (await payer.PayAsync(recipient, 100), await payer.PayAsync(recipient, 200), await payer.PayAsync(recipient, 300));
        await server.AskAsync($"update payments.payments set state = 'completed' where id in ('{over}', '{told}')", name);
        await server.AskAsync($"update payments.payments set told_at = now() where id = '{told}'", name); // its bank has said something since
        await using var connection = await OpenAsync(new NpgsqlConnectionStringBuilder(server.AppDatabase) { Database = name }.ConnectionString);
        await using (await connection.BeginTransactionAsync(Cancelled))
        {
            Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.payments"));
            await RunAsync(connection, "select set_config('payzo.looks_for_unfinished', 'yes', true)");

            Assert.Equal($"{open},{told}", await AskAsync(connection, "select string_agg(id::text, ',' order by amount) from payments.payments"));
            foreach (var table in (string[])["payments.records", "payments.intents", "payments.reports", "accounts.customers", "banks.linked_accounts"])
            {
                Assert.Equal((table, "0"), (table, await AskAsync(connection, $"select count(*) from {table}")));
            }

            Assert.Equal(0, await RunAsync(connection, "update payments.payments set next_at = now()"));
        }

        Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.payments"));
    }

    /// <summary>A bank names a payment, and Payzo has to find out whose it is. It sees that one row, and only if it knows the whole reference.</summary>
    [Fact]
    public async Task The_door_for_a_reference_shows_one_payment_and_lets_nobody_change_it()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var (payment, _) = (await payer.PayAsync(recipient, 100), await payer.PayAsync(recipient, 200));
        var reference = await server.AskAsync($"select uetr from payments.payments where id = '{payment}'");
        await using var connection = await OpenAsync(server.AppDatabase);
        await using (await connection.BeginTransactionAsync(Cancelled))
        {
            Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.payments"));
            await RunAsync(connection, $"select set_config('payzo.payment_uetr', '{reference}', true)");

            Assert.Equal(payment.ToString(), await AskAsync(connection, "select string_agg(id::text, ',') from payments.payments"));
            foreach (var table in (string[])["payments.records", "payments.lines", "payments.reports", "accounts.customers", "banks.linked_accounts"])
            {
                Assert.Equal((table, "0"), (table, await AskAsync(connection, $"select count(*) from {table}")));
            }

            Assert.Equal(0, await RunAsync(connection, "update payments.payments set told_at = now()"));
            await RunAsync(connection, $"select set_config('payzo.payment_uetr', '{Guid.NewGuid()}', true)");
            Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.payments"));
        }

        Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.payments"));
    }

    /// <summary>Whoever scans a code has to find out whose it is. They see that one row, and only if they know the whole id.</summary>
    [Fact]
    public async Task The_door_for_a_QR_code_shows_one_row_and_lets_nobody_change_it()
    {
        var (person, other) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        await person.Browser.QrCodeAsync();
        await other.Browser.QrCodeAsync();
        var id = await server.IdOfAsync(person.Phone);
        var code = await server.AskAsync($"select id from payments.qr_codes where customer_id = '{id}'");
        await using var connection = await OpenAsync(server.AppDatabase);
        await using (await connection.BeginTransactionAsync(Cancelled))
        {
            Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.qr_codes"));
            await RunAsync(connection, $"select set_config('payzo.shown_code', '{code}', true)");

            Assert.Equal(id.ToString(), await AskAsync(connection, "select string_agg(customer_id::text, ',') from payments.qr_codes"));
            foreach (var table in (string[])["payments.payments", "payments.records", "payments.intents", "accounts.customers", "banks.linked_accounts"])
            {
                Assert.Equal((table, "0"), (table, await AskAsync(connection, $"select count(*) from {table}")));
            }

            Assert.Equal(0, await RunAsync(connection, "delete from payments.qr_codes"));

            await RunAsync(connection, $"select set_config('payzo.shown_code', '{Guid.NewGuid()}', true)");
            Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.qr_codes"));
        }

        Assert.Equal("0", await AskAsync(connection, "select count(*) from payments.qr_codes"));
        // Whose a code is, no server can change.
        Assert.Equal("False", await AskAsync(connection, "select has_any_column_privilege('payments.qr_codes', 'UPDATE')"));
    }

    /// <summary>
    /// The worker forgets addresses that nobody has confirmed, whoever they belong to. This door lets it delete them, and shows it none: a
    /// question that names a column would need to see the row, and finds nothing.
    /// </summary>
    [Fact]
    public async Task The_door_for_unconfirmed_addresses_deletes_the_old_ones_of_everybody_and_shows_none()
    {
        const string name = "payzo_unconfirmed_door";
        await server.NewDatabaseAsync(name);
        await server.AskAsync(
            """
            insert into notifications.new_emails (customer_id, address, code_id, asked_at, state)
            select gen_random_uuid(), 'encrypted', gen_random_uuid(), now() - age, 'Waiting'
            from unnest(array['25 hours', '24 hours 1 minute', '23 hours 59 minutes', '1 minute']::interval[]) age
            """, name);
        await using var connection = await OpenAsync(server.WorkerDatabase(name));

        Assert.Equal("0", await AskAsync(connection, "select count(*) from notifications.new_emails"));
        Assert.Equal(0, await RunAsync(connection, "delete from notifications.new_emails where asked_at < now()"));
        Assert.Equal(0, await RunAsync(connection, "update notifications.new_emails set state = 'Sent'"));
        Assert.Equal(2, await RunAsync(connection, "delete from notifications.new_emails"));

        Assert.Equal("2 t", await server.AskAsync("select concat_ws(' ', count(*), min(asked_at) > now() - interval '1 day') from notifications.new_emails", name));
    }

    /// <summary>
    /// Five things can show somebody the rows of others: the door for unfinished payments, the one for whoever tells people about a
    /// payment, the one for a payment that a bank names, the one for a code that was scanned, and a transaction that changes its customer in
    /// the middle. Each has one place that needs it.
    /// </summary>
    [Fact]
    public void Only_five_places_look_beyond_the_current_customer()
    {
        Assert.Equal(
            [nameof(ToldPayments)],
            ServerCode.TypesThat((_, instruction) => instruction.Operand is string text && text.Contains(ToldPayments.UetrSetting, StringComparison.Ordinal)));
        Assert.Equal(
            [nameof(QrCodeStore)],
            ServerCode.TypesThat((_, instruction) => instruction.Operand is string text && text.Contains(QrCodeStore.ShownCodeSetting, StringComparison.Ordinal)));
        // Whoever asks it whose code this is has to count that, and only one place does.
        Assert.Equal([nameof(RecipientSearch)], ServerCode.CallersOf(typeof(QrCodeStore), nameof(QrCodeStore.FindCustomerAsync)));
        Assert.Equal(
            [nameof(PaymentNewsReader)],
            ServerCode.TypesThat((_, instruction) => instruction.Operand is string text && text.Contains(PaymentNewsReader.AnnouncedSetting, StringComparison.Ordinal)));
        Assert.Equal(
            [nameof(CarryPayments)],
            ServerCode.TypesThat((_, instruction) => instruction.Operand is string text && text.Contains(CarryPayments.LooksForUnfinishedSetting, StringComparison.Ordinal)));
        Assert.Equal([nameof(PaymentStore)], ServerCode.CallersOf(typeof(ForAnotherCustomer), nameof(ForAnotherCustomer.AsCustomerAsync)));
    }

    [Fact]
    public async Task Every_table_with_rows_of_customers_is_protected()
    {
        await using var connection = await OpenAsync(server.OwnerOfEverything);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        await RunAsync(connection, ProtectedLikeAllOthers(Example));

        Assert.Equal(HoldNothingOfCustomers.Order(), (await UnprotectedAsync(connection)).Order());

        // This check does notice a table that a migration forgot, one that its owner could read, one that takes rows
        // for anybody, one that shows everything as long as nobody is signed in, and a view.
        await RunAsync(connection,
            $"""
            create table accounts.forgotten (customer_id uuid);
            {ProtectedLikeAllOthers("accounts.half_done")}
            alter table accounts.half_done no force row level security;
            {ProtectedLikeAllOthers("accounts.takes_anything")}
            alter policy own_rows on accounts.takes_anything with check (true);
            {ProtectedLikeAllOthers("accounts.usually_open")}
            alter policy own_rows on accounts.usually_open using (
              customer_id = (select nullif(current_setting('payzo.customer_id', true), '')::uuid)
              or nullif(current_setting('payzo.customer_id', true), '') is null);
            create view accounts.way_around as select * from accounts.customers;
            """);
        Assert.Equal(
            ["accounts.forgotten", "accounts.half_done", "accounts.takes_anything", "accounts.usually_open", "accounts.way_around"],
            (await UnprotectedAsync(connection)).Except(HoldNothingOfCustomers));
    }

    [Fact]
    public async Task There_are_no_other_ways_to_see_a_row()
    {
        await using var connection = await OpenAsync(server.OwnerOfEverything);

        var policies = await AskAsync(connection,
            """
            select string_agg(format('%s.%s: %s (%s) %s', schemaname, tablename, policyname, cmd, array_to_string(roles, ' ')), ';' order by schemaname collate "C", tablename collate "C", policyname collate "C")
            from pg_policies where policyname <> 'own_rows'
            """);
        // All of the worker's own ways ask the same question, and it is the one that the servers' ask.
        var workersOwnQuestions = await AskAsync(connection,
            """
            select string_agg(distinct w.qual || coalesce(w.with_check, ''), ';') || ' ' || bool_and(w.qual = o.qual)
            from pg_policies w join pg_policies o using (schemaname, tablename) where w.policyname = 'own_rows_for_worker' and o.policyname = 'own_rows'
            """);
        var functionsWithMoreRights = await AskAsync(connection,
            """
            select string_agg(p.oid::regprocedure::text, ';') from pg_proc p join pg_namespace n on n.oid = p.pronamespace
            where p.prosecdef and n.nspname not in ('pg_catalog', 'information_schema')
            """);

        Assert.Equal(string.Join(';', OtherDoors), policies);
        Assert.Equal("(customer_id = ( SELECT (NULLIF(current_setting('payzo.customer_id'::text, true), ''::text))::uuid AS \"nullif\")) true", workersOwnQuestions);
        Assert.Equal("", functionsWithMoreRights);
    }

    [Theory]
    [InlineData("payzo_app")]
    [InlineData("payzo_worker")]
    public async Task The_server_and_the_worker_sign_in_as_somebody_who_cannot_get_around_this(string user)
    {
        await using var connection = await OpenAsync(user == "payzo_app" ? server.AppDatabase : server.WorkerDatabase());

        Assert.Equal(user, await AskAsync(connection, "select current_user"));
        Assert.Equal("f f f f", await AskAsync(connection,
            "select concat_ws(' ', rolsuper, rolbypassrls, rolcreaterole, rolcreatedb) from pg_roles where rolname = current_user"));
        Assert.Equal("0", await AskAsync(connection, "select count(*) from pg_auth_members where member = current_user::regrole"));
        Assert.Equal("0", await AskAsync(connection, "select count(*) from pg_class where relowner = current_user::regrole"));

        // These two rights go around the policies.
        Assert.Equal("", await AskAsync(connection,
            """
            select string_agg(c.oid::regclass::text, ';') from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p') and n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg_toast%'
              and (has_table_privilege(c.oid, 'TRUNCATE') or has_table_privilege(c.oid, 'REFERENCES'))
            """));
    }

    /// <summary>
    /// Everything that the worker can do in the database, by each table and column. docs/adr/0001-row-level-security.md has the same list. It
    /// needs none of an account's number, a cookie, a PIN or an amount in <c>payments.payments</c>, and changes nothing about a payment.
    /// </summary>
    private static readonly string[] RightsOfTheWorker =
    [
        "accounts.sessions: SELECT (id, customer_id, signed_in_at, last_used_at)",
        "events.published: DELETE, SELECT",
        "events.published: UPDATE (Content, Retries, ExpiresAt, StatusName)",
        "events.received: DELETE, INSERT, SELECT",
        "events.received: UPDATE (Content, Retries, ExpiresAt, StatusName)",
        "notifications.choices: SELECT",
        "notifications.emails: SELECT",
        "notifications.emails: UPDATE (refused_at)",
        "notifications.messages: INSERT, SELECT",
        "notifications.messages: UPDATE (tries, not_before, sent_at, dropped_at)",
        "notifications.new_emails: DELETE, SELECT",
        "notifications.new_emails: UPDATE (state, code_hash, code_ends_at)",
        "notifications.notices: DELETE, INSERT, SELECT",
        "notifications.phone_addresses: DELETE, SELECT",
        "notifications.phones: DELETE, SELECT",
        "payments.money_back: SELECT",
        "payments.payments: SELECT (id, customer_id, recipient_id)",
        "payments.records: SELECT",
        "security.data_protection_keys: SELECT",
    ];

    [Fact]
    public async Task The_worker_can_do_exactly_this_and_nothing_more()
    {
        await using var connection = await OpenAsync(server.WorkerDatabase());

        var rights = await AskAsync(connection,
            """
            with tables as (
              select c.oid, format('%s.%s', n.nspname, c.relname) as name from pg_class c join pg_namespace n on n.oid = c.relnamespace
              where c.relkind in ('r', 'p', 'v', 'm', 'f') and n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg_toast%')
            select string_agg(line, ';' order by line collate "C") from (
              select format('%s: %s', name, string_agg(what, ', ' order by what)) as line
              from tables, unnest(array['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) what
              where has_table_privilege(oid, what) group by name
              union all
              select format('%s: %s (%s)', name, what, string_agg(attname, ', ' order by attnum))
              from tables join pg_attribute on attrelid = oid and attnum > 0 and not attisdropped, unnest(array['SELECT', 'INSERT', 'UPDATE', 'REFERENCES']) what
              where has_column_privilege(oid, attnum, what) and not has_table_privilege(oid, what) group by name, what) lines
            """);

        Assert.Equal(RightsOfTheWorker, rights.Split(';'));
    }

    /// <summary>A table that a migration protects as it should. Its policy is what those of all others have to be.</summary>
    private const string Example = "accounts.example";

    /// <summary>Makes a table the way a migration does.</summary>
    private static string ProtectedLikeAllOthers(string table)
    {
        var migration = new MigrationBuilder(activeProvider: null);
        migration.ShowRowsOnlyToTheirCustomer(table);
        return $"create table {table} (customer_id uuid); {Assert.IsType<SqlOperation>(Assert.Single(migration.Operations)).Sql}";
    }

    /// <summary>
    /// What shows rows without asking whose they are: a table whose own policy is missing, isn't exactly the one of
    /// <see cref="Example"/> or doesn't hold for its owner, a view that looks with the rights of its owner, and a
    /// materialized view, which can't have a policy. A customer's own row is the only one that is found by its id.
    /// </summary>
    private static async Task<string[]> UnprotectedAsync(NpgsqlConnection connection) =>
        (await AskAsync(connection,
            $"""
            select string_agg(n.nspname || '.' || c.relname, ';' order by n.nspname, c.relname)
            from pg_class c join pg_namespace n on n.oid = c.relnamespace
            where n.nspname not in ('pg_catalog', 'information_schema') and n.nspname not like 'pg_toast%'
              and case
                when c.relkind in ('r', 'p') then not (c.relrowsecurity and c.relforcerowsecurity and exists (
                  select from pg_policy p, pg_policy example
                  where p.polrelid = c.oid and p.polname = 'own_rows' and example.polrelid = '{Example}'::regclass
                    and (p.polcmd, p.polpermissive, p.polroles) = (example.polcmd, example.polpermissive, example.polroles)
                    and p.polwithcheck is null
                    and case when c.oid = 'accounts.customers'::regclass
                      then replace(pg_get_expr(p.polqual, p.polrelid), '(id = ', '(customer_id = ')
                      else pg_get_expr(p.polqual, p.polrelid)
                    end = pg_get_expr(example.polqual, example.polrelid)))
                when c.relkind = 'v' then not coalesce('security_invoker=true' = any (c.reloptions), false)
                else c.relkind = 'm'
              end
            """)).Split(';');

    private static async Task<(int Customers, int Sessions)> CountAsync(PayzoServer.RunningServer copy, Guid? customer, bool commit)
    {
        await using var scope = copy.Services.CreateAsyncScope();
        if (customer is { } id)
        {
            scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
        }

        var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(Cancelled);
        var counts = (await database.Customers.CountAsync(Cancelled), await database.Sessions.CountAsync(Cancelled));
        if (commit)
        {
            await transaction.CommitAsync(Cancelled);
        }

        return counts;
    }

    private async Task<Guid> NewCustomerAsync()
    {
        var browser = new Browser(server.Http);
        return await server.IdOfAsync(await browser.SignUpWithNewNumberAsync());
    }

    private static async Task<NpgsqlConnection> OpenAsync(string database)
    {
        var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Cancelled);
        return connection;
    }

    private static async Task<int> RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(Cancelled);
    }

    private static async Task<string> AskAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return $"{await command.ExecuteScalarAsync(Cancelled)}";
    }
}
