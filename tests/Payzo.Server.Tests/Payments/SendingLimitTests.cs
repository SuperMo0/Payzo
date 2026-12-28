using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Paying;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Limits;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// How much somebody can send in a day and in a month: 50,000 and 300,000 lira. A thief, or somebody who talks a person into
/// paying, gets no more than that.
/// </summary>
public sealed class SendingLimitTests(PayzoServer server)
{
    /// <summary>In hundredths.</summary>
    private const long Lira = 100;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Somebody_sees_what_they_can_still_send_before_they_pay()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var before = await payer.Browser.GetAsync("/sending-limit");
        Assert.Equal((HttpStatusCode.OK, "SYP"), (before.Status, before.Body.GetProperty("currency").GetString()));
        Assert.Equal((50_000 * Lira, 300_000 * Lira), (MostIn(before, "today"), MostIn(before, "thisMonth")));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(before.Body));
        Assert.Equal((50_000 * Lira, RenewsAt(before.Body, "today")), LeastIn(before.Body));

        var intent = await payer.PrepareAsync(recipient.Phone, 12_000 * Lira);
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(intent.Body.GetProperty("sendingLimit"))); // nothing is approved yet
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent.Body.GetProperty("id").GetGuid())).Status);

        var left = (38_000 * Lira, "day", 38_000 * Lira, 288_000 * Lira);
        Assert.Equal(left, await LimitAsync(payer));
        var next = (await payer.PrepareAsync(recipient.Phone, 100)).Body;
        Assert.Equal(left, LimitIn(next.GetProperty("sendingLimit")));
        Assert.Equal(left, LimitIn((await payer.Browser.GetAsync($"/payment-intents/{next.GetProperty("id").GetGuid()}")).Body.GetProperty("sendingLimit")));

        // Whoever gets money has sent nothing.
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(recipient));
    }

    /// <summary>
    /// All of a payment is back a minute after it had arrived. It stays "completed", so it goes on counting for the day on which it was approved (ADR 0005).
    /// </summary>
    [Fact]
    public async Task What_comes_back_after_the_end_still_counts()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 12_000 * Lira);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var left = await LimitAsync(payer);
        await stage.SendBackAsync(payment, 12_000);
        await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))));
        await stage.TurnAsync(payment, Minute);

        Assert.Equal(12_000 * Lira, (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("amountBack").GetInt64());
        Assert.Equal((38_000 * Lira, "day", 38_000 * Lira, 288_000 * Lira), left);
        Assert.Equal(left, await LimitAsync(payer));
    }

    [Fact]
    public async Task A_payment_over_the_limit_is_refused_before_anybody_approves_it_and_what_is_left_can_be_sent()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var tooMuch = await payer.PrepareAsync(recipient.Phone, (50_000 * Lira) + 1);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (tooMuch.Status, tooMuch.Problem));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(tooMuch.Body.GetProperty("sendingLimit")));

        // Both fit, each for itself. They were prepared in two windows.
        var (first, second) = (await payer.IntentAsync(recipient, 30_000 * Lira), await payer.IntentAsync(recipient, 25_000 * Lira));
        var paid = await payer.ApproveAsync(first);
        Assert.Equal(HttpStatusCode.Created, paid.Status);
        var refused = await payer.ApproveAsync(second);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (refused.Status, refused.Problem));
        Assert.Equal((20_000 * Lira, "day", 20_000 * Lira, 270_000 * Lira), LimitIn(refused.Body.GetProperty("sendingLimit")));

        // Exactly what is left goes through, and then nothing does.
        Assert.Equal("over-limit", (await payer.PrepareAsync(recipient.Phone, (20_000 * Lira) + 1)).Problem);
        await payer.PayAsync(recipient, 20_000 * Lira);
        Assert.Equal((0, "day", 0, 250_000 * Lira), LimitIn((await payer.PrepareAsync(recipient.Phone, 1)).Body.GetProperty("sendingLimit")));

        // Whoever approves the first one again hears what became of it, and nothing about a limit.
        var again = await payer.ApproveAsync(first);
        Assert.Equal((HttpStatusCode.Created, paid.Body.GetProperty("id").GetGuid()), (again.Status, again.Body.GetProperty("id").GetGuid()));
        var payerId = await stage.IdOfAsync(payer);
        Assert.Equal("2 5000000", await stage.AskAsync($"select count(*) || ' ' || sum(amount) from payments.payments where customer_id = '{payerId}'"));
        Assert.Equal("3", await stage.AskAsync($"select count(*) from payments.intents where customer_id = '{payerId}'")); // what was refused isn't kept
    }

    /// <summary>
    /// A day begins at midnight in Damascus, when it is still nine in the evening in UTC. So does a month. The limits here are
    /// small, so that both of them count within three days.
    /// </summary>
    [Fact]
    public async Task Days_and_months_begin_at_midnight_in_Damascus()
    {
        await using var stage = Stage.Build(server, settings: Limits(aDay: 1_000, aMonth: 1_500));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await GoToAsync(stage, NextMonth - (2 * Minute), payer);
        await PaidAsync(1_000);
        var before = (await payer.Browser.GetAsync("/sending-limit")).Body;
        Assert.Equal((0, "day", 0, 500), LimitIn(before));
        Assert.Equal((NextMonth, NextMonth), (RenewsAt(before, "today"), RenewsAt(before, "thisMonth")));

        stage.Clock.SetUtcNow(NextMonth.AddMilliseconds(-1));
        Assert.Equal((0, "day", 0, 500), await LimitAsync(payer));
        stage.Clock.SetUtcNow(NextMonth);
        Assert.Equal((1_000, "day", 1_000, 1_500), await LimitAsync(payer));
        await PaidAsync(1_000);

        // Midnight in UTC, and the last moment of this day in Damascus.
        foreach (var sameDay in (DateTimeOffset[])[NextMonth.AddHours(3), NextMonth.AddDays(1).AddMilliseconds(-1)])
        {
            await GoToAsync(stage, sameDay, payer);
            Assert.Equal((0, "day", 0, 500), await LimitAsync(payer));
        }

        // From the second day on, less is left for the month than for the day.
        await GoToAsync(stage, NextMonth.AddDays(1), payer);
        Assert.Equal((500, "month", 1_000, 500), await LimitAsync(payer));
        Assert.Equal((500, "month", 1_000, 500), LimitIn((await payer.PrepareAsync(recipient.Phone, 501)).Body.GetProperty("sendingLimit")));
        await PaidAsync(500);
        var nothing = (await payer.Browser.GetAsync("/sending-limit")).Body;
        Assert.Equal((0, "month", 500, 0), LimitIn(nothing));
        Assert.Equal((NextMonth.AddDays(2), BeginningOfMonth(after: 1)), (RenewsAt(nothing, "today"), RenewsAt(nothing, "thisMonth")));
        Assert.Equal((1_500, BeginningOfMonth(after: 1)), LeastIn(nothing));

        async Task PaidAsync(long amount) => Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(recipient, amount)));
    }

    /// <summary>
    /// Nobody writes down here how far Damascus is ahead of UTC, because Syria has changed that before: in 2022 it was two hours in
    /// winter and three in summer, and three all year since then.
    /// </summary>
    [Theory]
    [InlineData("2027-02-28T20:59:59Z", "2027-02-28T21:00:00Z", "2027-02-28T21:00:00Z")]
    [InlineData("2027-02-28T21:00:00Z", "2027-03-01T21:00:00Z", "2027-03-31T21:00:00Z")]
    [InlineData("2027-12-31T21:00:00Z", "2028-01-01T21:00:00Z", "2028-01-31T21:00:00Z")] // a new year
    [InlineData("2028-02-28T21:00:00Z", "2028-02-29T21:00:00Z", "2028-02-29T21:00:00Z")] // the 29th of February
    [InlineData("2022-01-14T21:30:00Z", "2022-01-14T22:00:00Z", "2022-01-31T22:00:00Z")] // still the 14th, by half an hour
    [InlineData("2022-03-10T12:00:00Z", "2022-03-10T22:00:00Z", "2022-03-31T21:00:00Z")] // summer time begins in this month
    public async Task Days_and_months_end_when_they_do_in_Damascus(string now, string dayEnds, string monthEnds)
    {
        await using var scope = server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.NewGuid());
        await using var transaction = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

        var limit = await scope.ServiceProvider.GetRequiredService<SendingLimits>().FindAsync(TimeOf(now), nameIsChecked: true, TestContext.Current.CancellationToken);

        Assert.Equal((TimeOf(dayEnds), TimeOf(monthEnds)), (limit.Today.RenewsAt, limit.ThisMonth.RenewsAt));

        static DateTimeOffset TimeOf(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>Tomorrow doesn't help somebody who has used up the month too. So the month is what the app has to talk about.</summary>
    [Fact]
    public async Task If_day_and_month_leave_the_same_the_month_counts_and_a_lower_limit_leaves_nothing()
    {
        await using var stage = Stage.Build(server, settings: Limits(aDay: 1_000, aMonth: 1_000));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        Assert.Equal((1_000, "month", 1_000, 1_000), await LimitAsync(payer));
        await payer.PayAsync(recipient, 900);
        Assert.Equal((100, "month", 100, 100), await LimitAsync(payer));

        // Then the settings change, and the person has already sent more than they could now.
        await using var changed = server.Start(stage.Clock, [server.QuietDatabase, .. Limits(aDay: 800, aMonth: 2_000)]);
        Assert.Equal((0, "day", 0, 1_100), await LimitAsync(payer with { Browser = payer.Browser.Copy(changed.Http) }));
    }

    /// <summary>
    /// Two minutes before midnight somebody pays, and the bank never hears of it. After midnight nobody knows yet what became of
    /// it, and then it is refused. It belongs to the day and the month in which it was approved.
    /// </summary>
    [Theory]
    [InlineData(14, 270_000)] // in the middle of a month
    [InlineData(0, 300_000)] // with midnight, a new month begins too
    public async Task A_payment_counts_when_it_was_approved_and_no_more_once_it_is_refused(int day, long leftInTheNewDaysMonth)
    {
        var midnight = NextMonth.AddDays(day);
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await GoToAsync(stage, midnight - (2 * Minute), payer);
        var payment = await payer.PayAsync(recipient, 30_000 * Lira);
        stage.Messenger.Orders = Messenger.Lost;
        await stage.TurnAsync(payment);
        Assert.Equal((20_000 * Lira, "day", 20_000 * Lira, 270_000 * Lira), await LimitAsync(payer));

        stage.Clock.SetUtcNow(midnight);
        Assert.Equal("checking", await stage.TurnAsync(payment));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, leftInTheNewDaysMonth * Lira), await LimitAsync(payer));

        Assert.Equal("refused", (await stage.WaitAsync(payment, 17 * Minute))[^1].State);
        await payer.Browser.UnlockAsync();
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>
    /// The money of a payment that was refused or came back is there again, so it can be sent again. All others have left, or may
    /// have.
    /// </summary>
    [Fact]
    public async Task Only_what_was_refused_or_came_back_does_not_count()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 12_000 * Lira);

        foreach (var (state, counts) in ((string, bool)[])
            [("sending", true), ("checking", true), ("settled", true), ("completed", true), ("stopped", true), ("refused", false), ("returned", false)])
        {
            await stage.AskAsync($"update payments.payments set state = '{state}' where id = '{payment}'");

            var (today, month) = counts ? (38_000 * Lira, 288_000 * Lira) : (50_000 * Lira, 300_000 * Lira);
            Assert.Equal((state, (today, "day", today, month)), (state, await LimitAsync(payer)));
            Assert.Equal((state, null), (state, (await payer.PrepareAsync(recipient.Phone, today)).Problem));
            Assert.Equal((state, "over-limit"), (state, (await payer.PrepareAsync(recipient.Phone, today + 1)).Problem));
        }
    }

    /// <summary>The limit is for a person and not for an account: whoever links a second bank can't send twice as much.</summary>
    [Fact]
    public async Task All_accounts_of_a_person_count_together()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.LinkAsync(server.Bank, "cloud")).Status);
        var second = payer with { Account = (await payer.Browser.GetAsync("/linked-accounts")).Body[1].GetProperty("id").GetGuid() };

        await payer.PayAsync(recipient, 30_000 * Lira);

        Assert.Equal("over-limit", (await second.PrepareAsync(recipient.Phone, (20_000 * Lira) + 1)).Problem);
        await second.PayAsync(recipient, 20_000 * Lira);
        Assert.Equal((0, "day", 0, 250_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>
    /// Fifty at once, half of them at each of two copies of the server. Each has a little over 3,000 lira, so sixteen of them fit
    /// into 50,000, whichever these are. The PIN is right each time without anybody looking, because a person gets only ten
    /// looks at it in a minute.
    /// </summary>
    [Theory]
    [InlineData("day", 30_000_000)]
    [InlineData("month", 5_000_000)] // as much as for a day, and then the month counts
    public async Task Fifty_payments_approved_at_the_same_moment_on_two_servers_never_go_over_the_limit(string limit, long mostAMonth)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        (string, string)[] settings = [server.QuietDatabase, .. Limits(aDay: 5_000_000, mostAMonth), ("Payments:MostUnderway", "100")];
        await using var one = server.StartWith(Trust, clock, settings);
        await using var other = server.StartWith(Trust, clock, settings);
        var (payer, recipient) = (await server.NewPersonAsync(copy: one.Http), await server.NewPersonAsync(copy: one.Http));
        var intents = new List<Guid>();
        for (var i = 1; i <= 50; i++)
        {
            intents.Add(await payer.IntentAsync(recipient, (3_000 * Lira) + i)); // never the same twice, because that is refused too
        }

        var answers = await Task.WhenAll(intents.Select(
            (intent, i) => (payer with { Browser = payer.Browser.Copy(i % 2 == 0 ? one.Http : other.Http) }).ApproveAsync(intent)));

        Assert.Equal((16, 34), (answers.Count(answer => answer.Status == HttpStatusCode.Created), answers.Count(answer => answer.Problem == "over-limit")));
        var sent = answers.Where(answer => answer.Status == HttpStatusCode.Created).Sum(answer => answer.Body.GetProperty("amount").GetInt64());
        var left = await LimitAsync(payer);
        Assert.Equal((5_000_000 - sent, limit), (left.Left, left.Kind));

        static void Trust(IServiceCollection services) => services.AddScoped<IApprovals, AnyPinPays>();
    }

    /// <summary>
    /// With #38 people can pay a bank account by its number, and not every bank says whose it is. Of the 50,000 lira of a day, at
    /// most 5,000 can go to such accounts, to all of them together. The rest is there for everybody else.
    /// </summary>
    [Fact]
    public async Task Less_can_be_sent_to_accounts_whose_name_nobody_can_check()
    {
        var nameless = new ConcurrentBag<string>();
        await using var stage = Stage.Build(server, services: services => services.AddScoped<IPaymentAccounts>(
            provider => new SilentAboutNames(ActivatorUtilities.CreateInstance<PaymentAccounts>(provider), nameless)));
        var (payer, known, first, second) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        nameless.Add(first.AccountNumber);
        nameless.Add(second.AccountNumber);

        var refused = await payer.PrepareAsync(first.Phone, (5_000 * Lira) + 1);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (refused.Status, refused.Problem));
        var lower = refused.Body.GetProperty("sendingLimit");
        Assert.Equal((5_000 * Lira, "uncheckedName", 50_000 * Lira, 300_000 * Lira), LimitIn(lower));
        Assert.Equal((5_000 * Lira, RenewsAt(lower, "today")), LeastIn(lower)); // so the app doesn't have to know how much that limit is

        // Each of these two fits, and both together don't, although they go to different people.
        var (one, other) = (await payer.IntentAsync(first, 3_000 * Lira), await payer.IntentAsync(second, 2_500 * Lira));
        var paid = await payer.ApproveAsync(one);
        Assert.Equal(HttpStatusCode.Created, paid.Status);
        var tooMuch = await payer.ApproveAsync(other);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (tooMuch.Status, tooMuch.Problem));
        Assert.Equal((2_000 * Lira, "uncheckedName", 47_000 * Lira, 297_000 * Lira), LimitIn(tooMuch.Body.GetProperty("sendingLimit")));

        // Everybody else can still get the rest of the day, and that doesn't count here.
        Assert.Equal((47_000 * Lira, "day", 47_000 * Lira, 297_000 * Lira), await LimitAsync(payer));
        await payer.PayAsync(known, 46_000 * Lira);
        Assert.Equal((1_000 * Lira, "day", 1_000 * Lira, 251_000 * Lira), LimitIn((await payer.PrepareAsync(first.Phone, 100)).Body.GetProperty("sendingLimit")));

        // The money of a refused one is there again, and the next day everything is.
        Assert.Equal("completed", await stage.TurnAsync(paid.Body.GetProperty("id").GetGuid()));
        await stage.AskAsync($"update payments.payments set state = 'refused' where customer_id = '{await stage.IdOfAsync(payer)}' and amount = 4600000");
        Assert.Equal(2_000 * Lira, LimitIn((await payer.PrepareAsync(first.Phone, 100)).Body.GetProperty("sendingLimit")).Left);
        await GoToAsync(stage, stage.Clock.GetUtcNow().AddDays(1), payer);
        await payer.PayAsync(second, 5_000 * Lira);
    }

    /// <summary>
    /// Somebody who can write to the database says that a name was checked, although nobody could. That is under the seal, so the
    /// intent can't be approved, and the payment isn't sent. What was sent before is only added up, without looking at its seal
    /// (CLOUD-13 in the threat model).
    /// </summary>
    [Fact]
    public async Task An_unchecked_name_that_somebody_calls_checked_in_the_database_is_neither_approved_nor_sent()
    {
        var nameless = new ConcurrentBag<string>();
        await using var stage = Stage.Build(server, services: services => services.AddScoped<IPaymentAccounts>(
            provider => new SilentAboutNames(ActivatorUtilities.CreateInstance<PaymentAccounts>(provider), nameless)));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        nameless.Add(recipient.AccountNumber);
        var (intent, payment) = (await payer.IntentAsync(recipient, 100), await payer.PayAsync(recipient, 200));

        await stage.AskAsync($"update payments.intents set name_is_checked = true where id = '{intent}'; update payments.payments set name_is_checked = true where id = '{payment}'");

        Assert.Equal("unknown-intent", (await payer.ApproveAsync(intent)).Problem);
        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal("BadSeal", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// A bank had confirmed the name that the payer saw. Before they approve, nobody can confirm it any more. They have to read that
    /// first, and then the lower limit counts.
    /// </summary>
    [Fact]
    public async Task Nobody_approves_a_checked_name_that_is_not_checked_any_more()
    {
        var nameless = new ConcurrentBag<string>();
        await using var stage = Stage.Build(server, services: services => services.AddScoped<IPaymentAccounts>(
            provider => new SilentAboutNames(ActivatorUtilities.CreateInstance<PaymentAccounts>(provider), nameless)));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var intent = await payer.IntentAsync(recipient, 100);
        nameless.Add(recipient.AccountNumber);

        var refused = await payer.ApproveAsync(intent);

        Assert.Equal((HttpStatusCode.Conflict, "recipient-changed"), (refused.Status, refused.Problem));
        var again = (await payer.PrepareAsync(recipient.Phone, 100)).Body;
        Assert.Equal("uncheckedName", LimitIn(again.GetProperty("sendingLimit")).Kind);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(again.GetProperty("id").GetGuid())).Status);
    }

    /// <summary>
    /// One payment is being refused at the very moment when the next one is approved. As long as that isn't saved, the first one
    /// still counts. Afterwards there is room.
    /// </summary>
    [Fact]
    public async Task A_payment_counts_until_its_refusal_is_saved()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var next = await payer.IntentAsync(recipient, 25_000 * Lira);
        var first = await payer.PayAsync(recipient, 30_000 * Lira);

        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.OwnerOfEverything) { Database = PayzoServer.Quiet }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var refusing = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var step = new NpgsqlCommand($"update payments.payments set state = 'refused' where id = '{first}'", connection, refusing);
        Assert.Equal(1, await step.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));

        Assert.Equal("over-limit", (await payer.ApproveAsync(next)).Problem);
        await refusing.CommitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(next)).Status);
    }

    /// <summary>
    /// A limit of nothing, one that another limit makes useless, and one with too many zeros: more than a million lira a day, or
    /// five million a month.
    /// </summary>
    [Theory]
    [InlineData("MostSentADay", 0, "between 1 and 100000000")]
    [InlineData("MostSentAMonth", 0, "between 1 and 500000000")]
    [InlineData("MostSentADayToUncheckedNames", 0, "between 1 and 100000000")]
    [InlineData("MostSentADay", 100_000_001, "between 1 and 100000000")]
    [InlineData("MostSentAMonth", 500_000_001, "between 1 and 500000000")]
    [InlineData("MostSentADay", 30_000_001, "more in a day than in a month")]
    [InlineData("MostSentADayToUncheckedNames", 5_000_001, "more to unchecked names than to everybody")]
    public async Task The_server_does_not_start_with_a_limit_that_makes_no_sense(string setting, long value, string reason)
    {
        var printed = await server.RefusesToStartAsync(($"Payments:{setting}", $"{value}"));

        Assert.Contains(setting, printed, StringComparison.Ordinal);
        Assert.Contains(reason, printed, StringComparison.Ordinal);
    }

    /// <summary>The settings are in hundredths, so whoever changes one reads in the log what it comes to.</summary>
    [Fact]
    public async Task The_log_says_the_limits_in_lira_when_the_server_starts() =>
        Assert.Contains(
            "50,000.00 lira a day and 300,000.00 a month. Of a day's, 4,000.50 can go to accounts whose name nobody can check.",
            await server.PrintedWhenCallingAsync("/health/live", ("Payments:MostSentADayToUncheckedNames", "400050")), StringComparison.Ordinal);

    /// <summary>
    /// The app's client keeps only what the description of the API names. So the description has to say that a refusal, of an intent
    /// and of a payment, tells what is still possible.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/payment-intents")]
    [InlineData("/api/v1/payments")]
    public async Task The_description_of_the_API_names_what_a_refusal_says_about_the_limit(string address)
    {
        await using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "openapi", "payzo.json"));
        using var api = await JsonDocument.ParseAsync(file, cancellationToken: TestContext.Current.CancellationToken);

        var refusal = api.RootElement.GetProperty("paths").GetProperty(address).GetProperty("post").GetProperty("responses").GetProperty("409")
            .GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString()!.Split('/')[^1];
        var described = api.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(refusal).GetProperty("properties");

        Assert.Contains("#/components/schemas/SendingLimit\"", described.GetProperty("sendingLimit").GetRawText(), StringComparison.Ordinal);
        Assert.True(described.TryGetProperty("type", out _)); // and it is a problem like all others
    }

    /// <summary>
    /// The bank has limits of its own. It says so only once it has the payment, so the person reads that their bank refused it, and
    /// it isn't Payzo's limit that they meet.
    /// </summary>
    [Fact]
    public async Task A_refusal_because_of_the_banks_own_limit_comes_from_the_bank()
    {
        await using var stage = Stage.Build(server, core: right => new Strict(right));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());

        var payment = await payer.PayAsync(recipient, 12_000 * Lira); // Payzo has nothing against it

        Assert.Equal("refused", await stage.TurnAsync(payment));
        Assert.Equal("overBankLimit", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>The next time that a month begins in Damascus, at least some hours from now.</summary>
    private static DateTimeOffset NextMonth { get; } = BeginningOfMonth(after: 0);

    /// <summary>Damascus has been three hours ahead of UTC all year since 2022.</summary>
    private static DateTimeOffset BeginningOfMonth(int after)
    {
        var tomorrow = DateTime.UtcNow.AddDays(1);
        return new DateTimeOffset(tomorrow.Year, tomorrow.Month, 1, 0, 0, 0, TimeSpan.FromHours(3)).AddMonths(1 + after).ToUniversalTime();
    }

    /// <summary>
    /// Lets time pass, and unlocks the phone afterwards. Somebody uses it on the way, because a session ends after 30 days without.
    /// Only the clock of the stage can move: the page where people link an account has the real one.
    /// </summary>
    private static async Task GoToAsync(Stage stage, DateTimeOffset then, Person person)
    {
        while (stage.Clock.GetUtcNow() < then)
        {
            var next = stage.Clock.GetUtcNow().AddDays(20);
            stage.Clock.SetUtcNow(next < then ? next : then);
            Assert.Equal(HttpStatusCode.NoContent, (await person.Browser.UnlockAsync()).Status);
        }
    }

    private static async Task<(long Left, string? Kind, long Today, long ThisMonth)> LimitAsync(Person person) =>
        LimitIn((await person.Browser.GetAsync("/sending-limit")).Body);

    private static (long Left, string? Kind, long Today, long ThisMonth) LimitIn(JsonElement limit) => (
        limit.GetProperty("left").GetInt64(), limit.GetProperty("kind").GetString(),
        limit.GetProperty("today").GetProperty("left").GetInt64(), limit.GetProperty("thisMonth").GetProperty("left").GetInt64());

    /// <summary>How much the limit that leaves the least allows in all, and when that is there again.</summary>
    private static (long Most, DateTimeOffset RenewsAt) LeastIn(JsonElement limit) => (limit.GetProperty("most").GetInt64(), limit.GetProperty("renewsAt").GetDateTimeOffset());

    /// <summary>In hundredths. The lower limit has to fit into that of a day.</summary>
    private static (string Name, string Value)[] Limits(long aDay, long aMonth) =>
    [
        ("Payments:MostSentADay", $"{aDay}"), ("Payments:MostSentAMonth", $"{aMonth}"), ("Payments:MostSentADayToUncheckedNames", $"{Math.Min(aDay, 5_000 * Lira)}"),
    ];

    private static long MostIn(Answer answer, string period) => answer.Body.GetProperty(period).GetProperty("most").GetInt64();

    private static DateTimeOffset RenewsAt(JsonElement limit, string period) => limit.GetProperty(period).GetProperty("renewsAt").GetDateTimeOffset();

    /// <summary>Takes every PIN for a payment. For everything else it is as strict as always.</summary>
    internal sealed class AnyPinPays(Proofs right) : IApprovals
    {
        public Task<IResult> AskPhoneAsync(ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
            right.AskPhoneAsync(subject, context, cancellationToken);

        public Task<ApprovalCheck> CheckAsync(Proof proof, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
            subject.IsPayment ? Task.FromResult(new ApprovalCheck(new Approval(subject, "", ApprovedWith.Pin))) : right.CheckAsync(proof, subject, context, cancellationToken);

        public Task<IResult?> WhyNoPaymentAsync(CancellationToken cancellationToken) => right.WhyNoPaymentAsync(cancellationToken);
    }

    /// <summary>Doesn't say whose account it is, for some of them. That is what a bank without this ability does (ADR 0008).</summary>
    private sealed class SilentAboutNames(IPaymentAccounts right, IEnumerable<string> numbers) : IPaymentAccounts
    {
        public Task<bool> HasAnyAsync(CancellationToken cancellationToken) => right.HasAnyAsync(cancellationToken);

        public Task<PaymentAccount?> FindOwnAsync(Guid id, CancellationToken cancellationToken) => right.FindOwnAsync(id, cancellationToken);

        public async Task<PaymentAccount?> FindReceivingAsync(Guid customer, CancellationToken cancellationToken) =>
            Of(await right.FindReceivingAsync(customer, cancellationToken));

        public async Task<PaymentAccount?> FindReceivingAsync(DatabaseFacade transaction, Guid customer, CancellationToken cancellationToken) =>
            Of(await right.FindReceivingAsync(transaction, customer, cancellationToken));

        public string NameOf(string bank) => right.NameOf(bank);

        private PaymentAccount? Of(PaymentAccount? account) => account is null ? null : account with { NameIsChecked = !numbers.Contains(account.Number) };
    }

    /// <summary>A bank whose customer has sent as much today as it allows.</summary>
    private sealed class Strict(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => Task.FromResult(new BookingAnswer(BookingOutcome.OverLimit));
    }
}
