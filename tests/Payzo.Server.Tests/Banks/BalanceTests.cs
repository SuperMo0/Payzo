using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Operations;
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

    [Fact]
    public async Task A_gateway_that_calls_itself_something_else_than_in_our_settings_is_not_believed()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        await using var copy = server.Start(settings: ("Banks:Gateways:0:Issuer", "https://another-bank.example/"));

        Assert.Equal("bank-silent", (await browser.Copy(copy.Http).GetAsync(Address(id))).Problem);
    }

    /// <summary>
    /// For a balance the difference is only in the words. For a payment, silence and nonsense both mean that the money may
    /// have moved, and neither may ever look like a refusal.
    /// </summary>
    [Fact]
    public async Task A_bank_whose_answer_does_not_count_is_not_called_silent()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        // Its clock is four minutes ahead. It takes our question, and answers from the future.
        await using var bank = server.Bank.Another(new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(4)), settings: server.Bank.ItsName);
        await using var copy = server.Start(settings: ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri));

        var answer = await browser.Copy(copy.Http).GetAsync(Address(id));

        Assert.Equal((HttpStatusCode.FailedDependency, "balance-unclear"), (answer.Status, answer.Problem));
    }

    /// <summary>Rounded, it would look like an amount that the bank really has in its books.</summary>
    [Fact]
    public async Task The_gateway_rounds_no_amount_of_the_core_system()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        await using var bank = server.Bank.Another(
            services: services => services.AddKeyedScoped<ICoreSystem>(
                "jasmine", (provider, _) => new BadAtRounding(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"))),
            settings: server.Bank.ItsName);
        await using var copy = server.Start(settings: ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri));

        var answer = await browser.Copy(copy.Http).GetAsync(Address(id));

        Assert.Equal((HttpStatusCode.FailedDependency, "bank-silent"), (answer.Status, answer.Problem));
    }

    /// <summary>A question can come twice without harm. A payment through the same client must not.</summary>
    [Fact]
    public async Task Only_what_is_marked_as_safe_is_sent_to_a_bank_again()
    {
        var calls = 0;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var failing = builder.Build();
        failing.Run(context =>
        {
            Interlocked.Increment(ref calls);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Task.CompletedTask;
        });
        await failing.StartAsync(TestContext.Current.CancellationToken);
        using var bank = server.Services.GetRequiredService<IHttpClientFactory>().CreateClient(GatewayConnection.HttpClientFor("test-banks"));

        using var payment = new HttpRequestMessage(HttpMethod.Post, failing.Urls.Single());
        using var sent = await bank.SendAsync(payment, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);

        using var question = new HttpRequestMessage(HttpMethod.Post, failing.Urls.Single()).MarkAsSafeToRepeat();
        using var asked = await bank.SendAsync(question, TestContext.Current.CancellationToken);
        Assert.Equal(1 + 2, calls);
    }

    [Fact]
    public async Task One_customer_asks_only_so_often()
    {
        var (browser, id, _) = await NewCustomerWithAccountAsync();
        await using var copy = server.Start(settings: ("Banks:MostBalancesAnHour", "2"));

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => browser.Copy(copy.Http).GetAsync(Address(id))));

        Assert.Equal(2, answers.Count(answer => answer.Status == HttpStatusCode.OK));
        var refused = answers.First(answer => answer.Status != HttpStatusCode.OK);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-balances"), (refused.Status, refused.Problem));
        Assert.NotNull(refused.RetryAfter);
    }

    [Fact]
    public async Task Payzo_stores_no_balance_and_logs_none()
    {
        var printed = await server.PrintedWhileAsync(
            async http =>
            {
                var browser = new Browser(http);
                var number = await browser.SignUpWithNewNumberAsync();
                Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
                await SpendAsync(number, 250_000 - Rare);
                var id = (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetString()!;
                Assert.Equal(RareInHundredths, $"{(await BalanceAsync(browser, id)).Amount}");
            },
            [.. server.Bank.Settings.Select(setting => (setting.Name.Replace(":", "__", StringComparison.Ordinal), setting.Value)), ("Logging__LogLevel__Default", "Debug")]);

        Assert.Contains("Now listening on", printed, StringComparison.Ordinal);
        Assert.False(HasTheBalance(printed));

        var tables = await server.AskAsync("select string_agg(format('%I.%I', schemaname, tablename), ' ') from pg_tables where schemaname not in ('pg_catalog', 'information_schema')");
        Assert.Contains("banks.linked_accounts", tables, StringComparison.Ordinal);
        foreach (var table in tables.Split(' '))
        {
            Assert.Equal("0", await server.AskAsync($"select count(*) from {table} t where t::text like '%{RareInHundredths}%' or t::text like '%{RareInLira}%'"));
        }

        var redis = server.Services.GetRequiredService<IConnectionMultiplexer>();
        var store = redis.GetDatabase();
        await foreach (var key in redis.GetServers()[0].KeysAsync())
        {
            Assert.DoesNotContain("balance:", key.ToString(), StringComparison.Ordinal);
            RedisValue[] values = await store.KeyTypeAsync(key) switch
            {
                RedisType.Hash => await store.HashValuesAsync(key),
                RedisType.List => await store.ListRangeAsync(key),
                RedisType.String => [await store.StringGetAsync(key)],
                RedisType.None => [], // it ended since it was listed
                var other => throw new NotSupportedException($"{key} is a {other}, and nobody looks into it yet."),
            };
            Assert.DoesNotContain(values, value => HasTheBalance(value.ToString()));
        }
    }

    [Fact]
    public async Task The_traces_have_no_balance_in_them()
    {
        var (browser, id, number) = await NewCustomerWithAccountAsync();
        await SpendAsync(number, 250_000 - Rare);
        var traced = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true, // more than the server sends today
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => traced.Enqueue(string.Join(
                ' ', [activity.DisplayName, .. activity.TagObjects.Concat(activity.Events.SelectMany(one => one.Tags)).Select(tag => $"{tag.Key}={tag.Value}")])),
        };
        ActivitySource.AddActivityListener(listener);

        Assert.Equal(RareInHundredths, $"{(await BalanceAsync(browser, id)).Amount}");

        // The request itself ends a moment after its answer has arrived.
        while (!traced.Any(one => one.Contains("/balance", StringComparison.Ordinal)))
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.DoesNotContain(traced, HasTheBalance);
    }

    /// <summary>A balance that is nowhere by chance.</summary>
    private const decimal Rare = 176_543.21m;
    private const string RareInLira = "176543.21";
    private const string RareInHundredths = "17654321";

    private static bool HasTheBalance(string text) =>
        text.Contains(RareInHundredths, StringComparison.Ordinal) || text.Contains(RareInLira, StringComparison.Ordinal);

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

    /// <summary>A core system that is right except for its balances, which have a third decimal.</summary>
    private sealed class BadAtRounding(ICoreSystem right) : ICoreSystem
    {
        public async Task<Balance?> ReadBalanceAsync(string link, CancellationToken cancellationToken) =>
            await right.ReadBalanceAsync(link, cancellationToken) is { } balance ? balance with { Amount = 1250.505m } : null;

        public Task<Person?> FindPersonAsync(string link, CancellationToken cancellationToken) => right.FindPersonAsync(link, cancellationToken);

        public Task<string?> FindNameAsync(string accountNumber, CancellationToken cancellationToken) => right.FindNameAsync(accountNumber, cancellationToken);

        public Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => right.BookAsync(order, cancellationToken);

        public Task<Booking?> FindBookingAsync(string reference, CancellationToken cancellationToken) => right.FindBookingAsync(reference, cancellationToken);

        public Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken) => right.ListDayAsync(day, cancellationToken);

        public Task EndLinkAsync(string link, CancellationToken cancellationToken) => right.EndLinkAsync(link, cancellationToken);
    }
}
