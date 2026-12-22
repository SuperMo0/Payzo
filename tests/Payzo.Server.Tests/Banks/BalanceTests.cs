using System.Net;
using System.Net.Sockets;
using BankGateway.CoreSystem;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Tests.Accounts;
using StackExchange.Redis;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>What a person reads about their balance, and that nothing remembers it.</summary>
public sealed class BalanceTests(PayzoServer server)
{
    [Fact]
    public async Task The_balance_is_what_the_bank_has_in_its_books_at_this_moment()
    {
        var (browser, id, number) = await NewCustomerWithAccountAsync();
        Assert.Equal(("SYP", 25_000_000), await BalanceAsync(browser, id));

        await SpendAsync(number, 1_250.50m);

        Assert.Equal(("SYP", 24_874_950), await BalanceAsync(browser, id));
    }

    [Fact]
    public async Task Nobody_reads_the_balance_of_somebody_else()
    {
        var (_, id, _) = await NewCustomerWithAccountAsync();
        var (stranger, _, _) = await NewCustomerWithAccountAsync();

        var theirs = await stranger.GetAsync(Address(id));
        var none = await stranger.GetAsync(Address($"{Guid.NewGuid()}"));

        Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), (theirs.Status, theirs.Problem));
        Assert.Equal((none.Status, none.Problem), (theirs.Status, theirs.Problem)); // so nobody learns that it is there
        Assert.Equal(HttpStatusCode.Unauthorized, (await new Browser(server.Http).GetAsync(Address(id))).Status);
    }

    [Fact]
    public async Task A_bank_that_shows_no_balances_is_not_asked()
    {
        var browser = new Browser(server.Http);
        await browser.SignUpWithNewNumberAsync();
        await browser.LinkAsync(server.Bank);
        await browser.LinkAsync(server.Bank, "cloud");

        var accounts = (await browser.GetAsync("/linked-accounts")).Body.EnumerateArray().ToList();

        Assert.Equal([true, false], accounts.Select(account => account.GetProperty("showsBalance").GetBoolean()));
        Assert.Equal("balance-not-shown", (await browser.GetAsync(Address(accounts[1].GetProperty("id").GetString()!))).Problem);
    }

    [Fact]
    public async Task When_the_bank_has_ended_the_link_the_person_can_link_again()
    {
        var (browser, id, number) = await NewCustomerWithAccountAsync();
        await server.AskAsync($"delete from core.links where account_number = (select number from core.accounts join core.people on id = person_id where phone_number = '{number}')", "test_bank_core");

        var ended = await browser.GetAsync(Address(id));

        Assert.Equal((HttpStatusCode.Conflict, "link-ended"), (ended.Status, ended.Problem));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank, account: Linking.UseAccount)).Status);
        Assert.Equal(("SYP", 25_000_000), await BalanceAsync(browser, id));
    }

    [Fact]
    public async Task A_bank_that_does_not_answer_is_said_so_in_time()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        foreach (var address in (string[])["https://127.0.0.1:1/", $"https://{silent.LocalEndpoint}/"])
        {
            await using var copy = server.Start(settings: [("Banks:Gateways:0:ServerAddress", address), ("Banks:Patience", "00:00:01")]);

            var answer = await browser.Copy(copy.Http).GetAsync(Address(id)).WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);

            Assert.Equal((HttpStatusCode.FailedDependency, "bank-silent"), (answer.Status, answer.Problem));
        }
    }

    /// <summary>The bank answers, but its answer comes from another program than the one in our settings.</summary>
    [Fact]
    public async Task An_answer_that_another_bank_signed_is_not_shown()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        await using var copy = server.Start(settings: ("Banks:Gateways:0:ClientId", "payzo"), ("Banks:Gateways:0:Issuer", "https://another-bank.example/"));

        Assert.Equal("bank-silent", (await browser.Copy(copy.Http).GetAsync(Address(id))).Problem);
    }

    [Fact]
    public async Task One_customer_asks_only_so_often()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        await using var copy = server.Start(settings: [("Banks:MostBalancesAnHour", "2"), server.RedisOfItsOwn, server.SecondDatabase]);
        var fresh = new Browser(copy.Http);
        await fresh.SignUpWithNewNumberAsync();
        await fresh.LinkAsync(server.Bank);
        id = (await fresh.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetString()!;

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => fresh.Copy().GetAsync(Address(id))));

        Assert.Equal(2, answers.Count(answer => answer.Status == HttpStatusCode.OK));
        var refused = answers.First(answer => answer.Status != HttpStatusCode.OK);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-balances"), (refused.Status, refused.Problem));
        Assert.NotNull(refused.RetryAfter);
    }

    [Fact]
    public async Task Payzo_stores_no_balance_and_logs_none()
    {
        // An amount that is nowhere by chance.
        const string hundredths = "17654321";
        var printed = await server.PrintedWhileAsync(
            async http =>
            {
                var browser = new Browser(http);
                var number = await browser.SignUpWithNewNumberAsync();
                Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
                await SpendAsync(number, 250_000 - 176_543.21m);
                var id = (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetString()!;
                Assert.Equal(hundredths, $"{(await BalanceAsync(browser, id)).Amount}");
            },
            [.. server.Bank.Settings.Select(setting => (setting.Name.Replace(":", "__", StringComparison.Ordinal), setting.Value)), ("Logging__LogLevel__Default", "Debug")]);

        Assert.Contains("Now listening on", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("176543", printed, StringComparison.Ordinal);

        var tables = await server.AskAsync("select string_agg(format('%I.%I', schemaname, tablename), ' ') from pg_tables where schemaname not in ('pg_catalog', 'information_schema')");
        Assert.Contains("banks.linked_accounts", tables, StringComparison.Ordinal);
        foreach (var table in tables.Split(' '))
        {
            Assert.Equal("0", await server.AskAsync($"select count(*) from {table} t where t::text like '%176543%'"));
        }

        var redis = server.Services.GetRequiredService<IConnectionMultiplexer>();
        foreach (var key in redis.GetServers()[0].Keys(pattern: "*"))
        {
            Assert.DoesNotContain("balance:", key.ToString(), StringComparison.Ordinal);
            if (await redis.GetDatabase().KeyTypeAsync(key) == RedisType.String)
            {
                Assert.DoesNotContain("176543", (await redis.GetDatabase().StringGetAsync(key)).ToString(), StringComparison.Ordinal);
            }
        }
    }

    private static string Address(string id) => $"/linked-accounts/{id}/balance";

    private static async Task<(string? Currency, long Amount)> BalanceAsync(Browser browser, string id)
    {
        var answer = await browser.GetAsync(Address(id));
        Assert.Equal((HttpStatusCode.OK, null), (answer.Status, answer.Problem));
        return (answer.Body.GetProperty("currency").GetString(), answer.Body.GetProperty("amount").GetInt64());
    }

    /// <summary>Somebody with one linked account: their browser, the account's id in Payzo, and their phone number.</summary>
    private async Task<(Browser Browser, string Id, string Number)> NewCustomerWithAccountAsync()
    {
        var browser = new Browser(server.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
        return (browser, (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetString()!, number);
    }

    /// <summary>Money leaves the account of the person with this number, at the bank and without Payzo.</summary>
    private async Task SpendAsync(string number, decimal amount)
    {
        var account = await server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{number}'", "test_bank_core");
        var link = await server.Bank.AtTheCounterAsync(counter => counter.LinkAsync("jasmine", account, TestContext.Current.CancellationToken));
        var booked = await server.Bank.AskCoreAsync(core => core.BookAsync(
            new($"{Guid.NewGuid():N}", link, TestAccounts.TestMoney, amount, "SYP"), TestContext.Current.CancellationToken));
        Assert.Equal(BookingOutcome.Booked, booked.Outcome);
    }
}
