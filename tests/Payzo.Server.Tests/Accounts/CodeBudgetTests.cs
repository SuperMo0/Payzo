using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Codes cost money, and only so much a day: here five cents, which is five messages in Telegram. The last fifth is for
/// phones that have signed in before.
/// </summary>
public sealed class CodeBudgetTests(PayzoServer server) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(1), TimeSpan.Zero));
    private PayzoServer.RunningServer _server = null!;

    public ValueTask InitializeAsync()
    {
        _server = server.Start(_clock, ("SignIn:DailyBudgetUsd", "0.05"), server.RedisOfItsOwn);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task When_the_budget_is_used_up_sign_up_pauses_until_the_next_day()
    {
        var known = NewBrowser();
        var number = await known.SignUpWithNewNumberAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("code", (await NewBrowser().AskForCodeAsync(Browser.NewNumber())).Step);
        }

        var someone = Browser.NewNumber();
        var refused = await NewBrowser().AskForCodeAsync(someone);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.Status);
        Assert.Equal(("sign-up-paused", $"{24 * 3600}"), (refused.Problem, refused.RetryAfter));
        Assert.Equal(0, PretendTelegram.Shared.QuestionsAbout(someone)); // the question costs money too

        // Bots can't keep out somebody who signed in on this phone before. There is an end to that as well.
        Assert.Equal("verifyPin", (await known.ProveAsync(number)).Step);
        await known.SignInAsync();
        Assert.Equal("sign-up-paused", (await known.AskForCodeAsync(number)).Problem);

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal("code", (await NewBrowser().AskForCodeAsync(someone)).Step);
    }

    /// <summary>As docs/adr/0009-codes-and-abuse.md says it, and as it is until somebody sets another amount.</summary>
    [Fact]
    public async Task Without_a_setting_a_day_has_twenty_codes_and_a_fifth_is_for_known_phones()
    {
        var usual = new SignInOptions().DailyBudgetUsd.ToString(CultureInfo.InvariantCulture);
        await using var copy = server.Start(_clock, ("SignIn:DailyBudgetUsd", usual), server.RedisOfItsOwn);
        var (one, other) = (new Browser(copy.Http), new Browser(copy.Http));
        var (number, otherNumber) = (await one.SignUpWithNewNumberAsync(), await other.SignUpWithNewNumberAsync());
        for (var i = 2; i < 16; i++)
        {
            Assert.Equal("code", (await new Browser(copy.Http).AskForCodeAsync(Browser.NewNumber())).Step);
        }

        Assert.Equal("sign-up-paused", (await new Browser(copy.Http).AskForCodeAsync(Browser.NewNumber())).Problem);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("verifyPin", (await one.ProveAsync(number)).Step);
            await one.SignInAsync();
        }

        Assert.Equal("verifyPin", (await other.ProveAsync(otherNumber)).Step);
        await other.SignInAsync();
        Assert.Equal("sign-up-paused", (await other.AskForCodeAsync(otherNumber)).Problem);
    }

    [Fact]
    public async Task Many_requests_at_the_same_moment_cannot_spend_more()
    {
        // Over two copies of the server, which share the budget.
        var redis = server.RedisOfItsOwn;
        await using var one = server.Start(_clock, ("SignIn:DailyBudgetUsd", "0.05"), redis);
        await using var other = server.Start(_clock, ("SignIn:DailyBudgetUsd", "0.05"), redis);
        for (var day = 0; day < 5; day++)
        {
            // The sums are solved before, so that nothing holds the requests apart.
            var requests = await Task.WhenAll(Enumerable.Range(0, 60).Select(async i =>
            {
                var browser = new Browser(i % 2 == 0 ? one.Http : other.Http);
                return (Browser: browser, Number: Browser.NewNumber(), Solution: await browser.SolveBotCheckAsync());
            }));

            var answers = await Task.WhenAll(requests.Select(request =>
                request.Browser.PostAsync("/sign-in/code", new { phone = request.Number, botCheck = request.Solution })));

            Assert.Equal(4, answers.Count(answer => answer.Step == "code"));
            Assert.Equal(56, answers.Count(answer => answer.Problem == "sign-up-paused"));
            Assert.Equal(4, requests.Sum(request => PretendTelegram.Shared.QuestionsAbout(request.Number)));
            _clock.Advance(TimeSpan.FromDays(1));
        }
    }

    /// <summary>A robot that has a number can sign in with it, but not use up what is kept for everybody who has signed in.</summary>
    [Fact]
    public async Task One_number_can_use_what_is_kept_for_known_phones_three_times_a_day()
    {
        await using var copy = server.Start(_clock, ("SignIn:DailyBudgetUsd", "0.25"), server.RedisOfItsOwn);
        var (robot, customer) = (new Browser(copy.Http), new Browser(copy.Http));
        var (its, theirs) = (await robot.SignUpWithNewNumberAsync(), await customer.SignUpWithNewNumberAsync());
        for (var i = 0; i < 18; i++) // with the two before, four fifths of the money
        {
            Assert.Equal("code", (await new Browser(copy.Http).AskForCodeAsync(Browser.NewNumber())).Step);
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("verifyPin", (await robot.ProveAsync(its)).Step);
            Assert.Equal(HttpStatusCode.NoContent, (await robot.SignInAsync()).Status);
        }

        Assert.Equal("sign-up-paused", (await robot.AskForCodeAsync(its)).Problem);
        Assert.Equal("verifyPin", (await customer.ProveAsync(theirs)).Step);
    }

    [Fact]
    public async Task What_is_kept_for_known_phones_is_not_used_up_by_codes_that_could_not_be_sent()
    {
        await using var copy = server.Start(_clock, ("SignIn:DailyBudgetUsd", "0.25"), server.RedisOfItsOwn);
        var customer = new Browser(copy.Http);
        var number = await customer.SignUpWithNewNumberAsync();
        for (var i = 0; i < 19; i++)
        {
            await new Browser(copy.Http).AskForCodeAsync(Browser.NewNumber());
        }

        PretendTelegram.Shared.Treat(number, TelegramMood.NoMoney);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("code-not-sent", (await customer.AskForCodeAsync(number)).Problem);
        }

        PretendTelegram.Shared.Treat(number, TelegramMood.Fine);
        Assert.Equal("verifyPin", (await customer.ProveAsync(number)).Step);
    }

    [Fact]
    public async Task What_costs_nothing_uses_nothing_up()
    {
        for (var i = 0; i < 8; i++)
        {
            var number = Browser.NewNumber();
            PretendTelegram.Shared.Treat(number, i % 2 == 0 ? TelegramMood.NoTelegram : TelegramMood.NoMoney);
            await NewBrowser().AskForCodeAsync(number);
        }

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("code", (await NewBrowser().AskForCodeAsync(Browser.NewNumber())).Step);
        }
    }

    [Fact]
    public async Task Money_that_Telegram_gives_back_can_be_spent_again_once()
    {
        var number = Browser.NewNumber();
        await NewBrowser().AskForCodeAsync(number);
        for (var i = 0; i < 3; i++)
        {
            await NewBrowser().AskForCodeAsync(Browser.NewNumber());
        }

        var message = Assert.Single(PretendTelegram.Shared.MessagesOf(number));
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ => // it repeats itself, here at the same moment
        {
            using var report = PretendTelegram.Report(
                PretendTelegram.BodyOf(message, "expired", _clock.GetUtcNow().ToUnixTimeSeconds(), isRefunded: true), _clock.GetUtcNow());
            using var answer = await _server.Http.SendAsync(report, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }));

        Assert.Equal("code", (await NewBrowser().AskForCodeAsync(Browser.NewNumber())).Step);
        Assert.Equal("sign-up-paused", (await NewBrowser().AskForCodeAsync(Browser.NewNumber())).Problem);
    }

    /// <summary>The names are fixed, because an alarm is set on them.</summary>
    [Fact]
    public async Task The_operator_is_told_once_a_day_in_the_log_and_each_time_in_the_metrics()
    {
        using var paused = new Measured("payzo.codes.paused", _server);
        using var cost = new Measured("payzo.codes.cost", _server);
        for (var i = 0; i < 7; i++)
        {
            await NewBrowser().AskForCodeAsync(Browser.NewNumber());
        }

        Assert.Equal(3, paused.Sum);
        Assert.Equal(0.04, cost.Sum, precision: 6);

        var printed = await server.PrintedWhileAsync(
            async http =>
            {
                for (var i = 0; i < 7; i++)
                {
                    await new Browser(http).AskForCodeAsync(Browser.NewNumber());
                }
            },
            ("SignIn:DailyBudgetUsd", "0.05"), server.RedisOfItsOwn);
        const string line = "Critical Payzo.Server.Modules.Accounts.Codes.CodeLog: Sign-up is paused until tomorrow: the daily budget of 0.05 US dollars";
        Assert.Equal(2, printed.Split(line).Length);
    }

    private Browser NewBrowser() => new(_server.Http);

    /// <summary>Adds up what one copy of the server measures.</summary>
    private sealed class Measured : IDisposable
    {
        private readonly MeterListener _listener = new();
        private double _sum;

        public Measured(string name, PayzoServer.RunningServer copy)
        {
            var factory = copy.Services.GetRequiredService<IMeterFactory>();
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Name == name && instrument.Meter.Scope == factory)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((_, value, _, _) => Add(value));
            _listener.SetMeasurementEventCallback<double>((_, value, _, _) => Add(value));
            _listener.Start();
        }

        public double Sum
        {
            get
            {
                lock (_listener)
                {
                    return _sum;
                }
            }
        }

        public void Dispose() => _listener.Dispose();

        private void Add(double value)
        {
            lock (_listener)
            {
                _sum += value;
            }
        }
    }
}
