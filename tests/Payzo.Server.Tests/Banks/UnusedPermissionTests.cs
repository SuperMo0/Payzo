using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Banks;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Every permission that a bank gave and that Payzo doesn't use goes back to the bank, also when the bank isn't there at that
/// moment. Otherwise it would count for up to a year. <see cref="RemoveAccountTests"/> has those of accounts that were removed.
/// </summary>
public sealed class UnusedPermissionTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>Agreeing at the bank again gives a new permission. The old one must not go on beside it.</summary>
    [Fact]
    public async Task The_one_from_before_goes_back_later_if_the_bank_does_not_take_it_when_somebody_links_again()
    {
        const string name = "payzo_linked_again";
        var database = await server.NewDatabaseAsync(name);
        await using var bank = server.Bank.ThatEndsNothing();
        await using var copy = server.Start(Waiting.InMinutes(0), database, bank.Setting());
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));
        Assert.Equal("0", await server.UnusedAsync(name)); // the one that is in use isn't there

        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank, account: Linking.UseAccount)).Status);

        Assert.Equal(account, Assert.Single(await browser.ShownAccountsAsync()));
        Assert.Equal(("1", "2"), (await server.UnusedAsync(name), await server.LinksAtTheBankAsync(number)));
        await ExpectToGoBackLaterAsync(name, database, number, left: "1");
        await using var now = server.Start(Waiting.InMinutes(0), database);
        Assert.Equal(HttpStatusCode.OK, (await browser.Copy(now.Http).GetAsync($"/linked-accounts/{account.Id}/balance")).Status);
    }

    /// <summary>For example of somebody whose number is another one at the bank. They have agreed there all the same.</summary>
    [Theory]
    [InlineData("payzo_refused_number", "phone_number = 'other-' || phone_number", "other-phone")]
    [InlineData("payzo_refused_age", "born_on = current_date - interval '17 years'", "too-young")]
    public async Task The_one_of_a_link_that_Payzo_refuses_goes_back_later_too(string name, string change, string problem)
    {
        var database = await server.NewDatabaseAsync(name);
        await using var bank = server.Bank.ThatEndsNothing();
        await using var copy = server.Start(Waiting.InMinutes(0), database, bank.Setting());
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var chosen = await (await browser.GoToBankAsync(server.Bank)).TapAsync(Linking.OpenAccount);
        var person = await server.AskAsync($"update core.people set {change} where phone_number = '{number}' returning id", "test_bank_core");

        var answer = await browser.ComeBackAsync((await chosen.TapAsync(Linking.Agree)).Address);

        Assert.Equal((HttpStatusCode.BadRequest, problem), (answer.Status, answer.Problem));
        await server.AskAsync($"update core.people set phone_number = '{number}' where id = '{person}'", "test_bank_core");
        Assert.Equal(("1", "1"), (await server.UnusedAsync(name), await server.LinksAtTheBankAsync(number)));
        await ExpectToGoBackLaterAsync(name, database, number, left: "0");
    }

    /// <summary>The bank gives the permission, and then says nothing any more: not whose number it is, and not that it takes it back.</summary>
    [Fact]
    public async Task The_one_of_a_link_that_fails_at_the_bank_goes_back_later_too()
    {
        const string name = "payzo_failed_link";
        var database = await server.NewDatabaseAsync(name);
        await using var bank = server.Bank.ThatEndsNothing();
        await using var halfABank = await Signpost.StartAsync(bank);
        await using var copy = server.Start(Waiting.InMinutes(0), database, halfABank.Setting);
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();

        var answer = await browser.LinkAsync(server.Bank);

        Assert.Equal((HttpStatusCode.FailedDependency, "bank-silent"), (answer.Status, answer.Problem));
        Assert.Equal(("1", "1"), (await server.UnusedAsync(name), await server.LinksAtTheBankAsync(number)));
        await ExpectToGoBackLaterAsync(name, database, number, left: "0");
    }

    /// <summary>Also when the mistake is ours: the database refuses to save the account, or even to note the permission.</summary>
    [Theory]
    [InlineData("payzo_no_new_accounts", "banks.linked_accounts")]
    [InlineData("payzo_no_notes", "banks.unused_permissions")]
    public async Task The_one_of_a_link_that_fails_at_Payzo_goes_back_at_once(string name, string table)
    {
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(Waiting.InMinutes(0), database);
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var back = await browser.AgreeAtBankAsync(server.Bank);
        Assert.Equal("1", await server.LinksAtTheBankAsync(number));
        await server.AskAsync($"revoke insert on {table} from payzo_app", name);

        Assert.Equal(HttpStatusCode.InternalServerError, (await browser.ComeBackAsync(back)).Status);

        Assert.Empty(await browser.ShownAccountsAsync());
        Assert.Equal(("0", "0"), (await server.UnusedAsync(name), await server.LinksAtTheBankAsync(number)));
    }

    /// <summary>
    /// A new permission is noted before anything else, so one that nobody comes to use goes back too, for example because this
    /// copy of the server stops there. If it is only slow, the link must not begin with a permission that is over.
    /// </summary>
    [Fact]
    public async Task A_link_that_takes_so_long_that_its_permission_goes_back_does_not_count()
    {
        const string name = "payzo_slow_link";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(Waiting.InMinutes(0), database);
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var back = await browser.AgreeAtBankAsync(server.Bank);
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await connection.OpenAsync(Cancelled);
        await using var pause = await connection.BeginTransactionAsync(Cancelled);
        await using var hold = new NpgsqlCommand("lock table banks.bank_customers in exclusive mode", connection);
        await hold.ExecuteNonQueryAsync(Cancelled);
        var answer = browser.ComeBackAsync(back);
        await server.UntilWaitingAsync(name, 1);
        Assert.Equal("1", await server.UnusedAsync(name));

        await ExpectToGoBackLaterAsync(name, database, number, left: "0");
        await pause.CommitAsync(Cancelled);

        Assert.Equal((HttpStatusCode.BadRequest, "link-over"), ((await answer).Status, (await answer).Problem));
        Assert.Empty(await browser.ShownAccountsAsync());
    }

    [Fact]
    public async Task A_copy_that_stops_while_it_tells_the_bank_leaves_the_permission_to_the_others()
    {
        const string name = "payzo_stopped_copy";
        var database = await server.NewDatabaseAsync(name);
        await using var bank = server.Bank.ThatEndsNothing();
        await using var copy = server.Start(Waiting.InMinutes(0), database, bank.Setting());
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.RemoveAsync(account.Id)).Status);
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();

        await using var stopping = server.Start(Waiting.InMinutes(5), database, ("Banks:Gateways:0:ServerAddress", $"https://{silent.LocalEndpoint}/"));
        using var call = await silent.AcceptTcpClientAsync(Cancelled).AsTask().WaitAsync(TimeSpan.FromSeconds(30), Cancelled);
        await stopping.DisposeAsync();

        Assert.Equal(("1", "1"), (await server.UnusedAsync(name), await server.LinksAtTheBankAsync(number)));
        await ExpectToGoBackLaterAsync(name, database, number, left: "0");
    }

    /// <summary>
    /// A copy of the server keeps them for itself only for a minute. One after the other, twenty at a silent bank would take more
    /// than three, and the other copies would begin with the same ones.
    /// </summary>
    [Fact]
    public async Task A_silent_bank_is_told_about_many_at_the_same_time()
    {
        const string name = "payzo_many_unused";
        var database = await server.NewDatabaseAsync(name);
        await using (var usual = server.Start(Waiting.InMinutes(0), database))
        await using (var scope = usual.Services.CreateAsyncScope())
        {
            var banks = scope.ServiceProvider.GetRequiredService<BanksDbContext>();
            var permissions = scope.ServiceProvider.GetRequiredService<UnusedPermissions>();
            await using var transaction = await banks.Database.BeginTransactionAsync(Cancelled);
            for (var i = 0; i < 20; i++)
            {
                permissions.Add("jasmine", $"token {i}");
            }

            await banks.SaveChangesAsync(Cancelled);
            await transaction.CommitAsync(Cancelled);
        }

        var calls = 0;
        await using var bank = await Signpost.StartAsync(
            server.Bank,
            build: signpost => signpost.MapPost("/silent", async (HttpContext context) =>
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }),
            change: (description, signpost) =>
            {
                description["revocation_endpoint"] = $"{signpost}silent";
                description["mtls_endpoint_aliases"]!["revocation_endpoint"] = $"{signpost}silent";
            });
        await using var copy = server.Start(Waiting.InMinutes(5), database, bank.Setting);

        await Waiting.UntilAsync(() => Task.FromResult(Volatile.Read(ref calls) >= 20));

        Assert.Equal("20", await server.UnusedAsync(name));
    }

    /// <summary>
    /// The log says to the millisecond who removed which account. So a row that had the same moment in it, or an id with a time
    /// inside, would say whose it was.
    /// </summary>
    [Fact]
    public async Task One_that_waits_says_only_on_which_day_it_was_given_up()
    {
        const string name = "payzo_only_the_day";
        var database = await server.NewDatabaseAsync(name);
        await using var bank = server.Bank.ThatEndsNothing();
        await using var copy = server.Start(settings: [database, bank.Setting()]);
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.RemoveAsync(account.Id)).Status);

        Assert.Equal("access,bank,id,tries,try_at,unused_since", await server.AskAsync(
            "select string_agg(key, ',' order by key) from banks.unused_permissions u, jsonb_object_keys(to_jsonb(u)) key", name));
        Assert.Equal("4/date/0", await server.AskAsync(
            "select uuid_extract_version(id) || '/' || pg_typeof(unused_since) || '/' || extract(second from try_at)::float from banks.unused_permissions", name));
    }

    /// <summary>What the server can't do, a hole in it can't do either: neither read out who had one, nor swap or keep a token.</summary>
    [Fact]
    public async Task The_server_can_change_nothing_about_one_but_when_the_bank_is_told()
    {
        Assert.Equal("DELETE,INSERT,SELECT", await server.AskAsync(
            "select string_agg(privilege_type, ',' order by privilege_type) from information_schema.table_privileges where table_schema = 'banks' and table_name = 'unused_permissions' and grantee <> 'payzo_owner'"));
        Assert.Equal("payzo_app: tries, payzo_app: try_at", await server.AskAsync(
            "select string_agg(grantee || ': ' || column_name, ', ' order by column_name) from information_schema.column_privileges where table_schema = 'banks' and table_name = 'unused_permissions' and grantee <> 'payzo_owner' and privilege_type = 'UPDATE'"));
    }

    /// <summary>Another copy of the server, for which it is later, reaches the bank again.</summary>
    /// <param name="left">How many permissions the bank should have in its books then.</param>
    private async Task ExpectToGoBackLaterAsync(string name, (string, string) database, string number, string left)
    {
        var clock = Waiting.InMinutes(10);
        await using var later = server.Start(clock, database);
        await Waiting.UntilAsync(async () => await server.UnusedAsync(name) == "0", clock);
        Assert.Equal(left, await server.LinksAtTheBankAsync(number));
    }
}
