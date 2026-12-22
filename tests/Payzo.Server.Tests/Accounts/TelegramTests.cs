using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Codes come by Telegram Gateway. No test sends anything to the real one.</summary>
public sealed partial class TelegramTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);
    private readonly string _number = Browser.NewNumber();

    [Fact]
    public async Task The_code_arrives_in_Telegram_and_the_app_hears_that_it_went_there()
    {
        Assert.Equal("telegram", Assert.Single((await _browser.GetAsync("/sign-in")).Body.GetProperty("channels").EnumerateArray()).GetString());

        var answer = await _browser.AskForCodeAsync(_number);

        Assert.Equal("telegram", answer.Body.GetProperty("channel").GetString());
        var message = Assert.Single(PretendTelegram.Shared.MessagesOf(_number));
        Assert.Equal(300, message.Ttl); // no longer than the code itself lasts
        Assert.Equal("https://payzo.example/api/v1/telegram/reports", message.CallbackUrl);
        Assert.Equal(1, PretendTelegram.Shared.QuestionsAbout(_number)); // and paid for once
        Assert.Equal("choosePin", (await _browser.CheckCodeAsync(message.Code)).Step);
    }

    [Fact]
    public async Task A_number_without_Telegram_is_told_so_and_another_one_can_be_typed_at_once()
    {
        PretendTelegram.Shared.Treat(_number, TelegramMood.NoTelegram);

        for (var i = 0; i < 6; i++) // more often than a number gets codes
        {
            var refused = await _browser.AskForCodeAsync(_number);
            Assert.Equal((HttpStatusCode.BadRequest, "number-without-telegram"), (refused.Status, refused.Problem));
        }

        Assert.Equal("phone", (await _browser.GetAsync("/sign-in")).Step);
        Assert.Equal("code", (await _browser.AskForCodeAsync(Browser.NewNumber())).Step);
        Assert.Equal("Telegram Unreachable 0.0000", await RecordOfAsync(_number));

        // They install Telegram.
        PretendTelegram.Shared.Treat(_number, TelegramMood.Fine);
        Assert.Equal("code", (await new Browser(server.Http).AskForCodeAsync(_number)).Step);
    }

    [Theory]
    [InlineData(TelegramMood.Down, "0.0100")] // a page of somebody in between says nothing about our money
    [InlineData(TelegramMood.NoMoney, "0.0000")]
    [InlineData(TelegramMood.Slow, "0.0100")] // it may have charged us before the answer got lost
    public async Task If_Telegram_does_not_answer_the_person_hears_it_and_can_try_again(TelegramMood mood, string cost)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        PretendTelegram.Shared.Treat(_number, mood);

        var asking = browser.AskForCodeAsync(_number);
        if (mood == TelegramMood.Slow)
        {
            await UntilAsync(() => PretendTelegram.Shared.QuestionsAbout(_number) == 1);
            clock.Advance(TimeSpan.FromSeconds(2.5)); // longer than that, nobody waits
        }

        var refused = await asking;

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "code-not-sent"), (refused.Status, refused.Problem));
        Assert.Equal($"Telegram Failed {cost}", await RecordOfAsync(_number));
        PretendTelegram.Shared.Treat(_number, TelegramMood.Fine);
        Assert.Equal("code", (await browser.AskForCodeAsync(_number)).Step);
    }

    /// <summary>Otherwise an hour without a way to Telegram would use up the money of the whole day, for nothing.</summary>
    [Theory]
    [InlineData("nobody listens there")]
    [InlineData("nobody has this name")]
    [InlineData("somebody else is there")]
    [InlineData("the connection never comes about")]
    public async Task What_certainly_never_reached_Telegram_costs_nothing(string why)
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var address = why switch
        {
            "nobody listens there" => "https://127.0.0.1:1/",
            "nobody has this name" => "https://telegram.invalid/",
            "somebody else is there" => server.Bank.Address.AbsoluteUri, // with a certificate that nobody trusts
            _ => $"https://{silent.LocalEndpoint}/",
        };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock, ("SignIn:Telegram:Address", address));

        var asking = new Browser(copy.Http).AskForCodeAsync(_number);
        if (why == "the connection never comes about")
        {
            using var call = await silent.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(2.5)); // longer than that, nobody waits
            await asking;
        }

        Assert.Equal("code-not-sent", (await asking).Problem);
        Assert.Equal("Telegram Failed 0.0000", await RecordOfAsync(_number));
    }

    /// <summary>The person has the message already, so telling them that it failed would only confuse them.</summary>
    [Fact]
    public async Task If_only_the_answer_gets_lost_the_code_still_counts_and_comes_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        PretendTelegram.Shared.Treat(_number, TelegramMood.LosesAnswer);

        var asking = browser.AskForCodeAsync(_number);
        await UntilAsync(() => PretendTelegram.Shared.MessagesOf(_number).Length == 1);
        clock.Advance(TimeSpan.FromSeconds(2.5));
        var waited = TimeSpan.FromSeconds(2.5);
        while (!asking.IsCompleted) // it waits a moment before it sends once more
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(0.1));
            waited += TimeSpan.FromSeconds(0.1);
        }

        Assert.Equal("code", (await asking).Step);
        Assert.InRange(waited, TimeSpan.Zero, TimeSpan.FromSeconds(9)); // the app waits for ten
        Assert.Equal("choosePin", (await browser.CheckCodeAsync(Assert.Single(Browser.CodesOf(_number)))).Step);
        Assert.Equal(1, PretendTelegram.Shared.QuestionsAbout(_number));
    }

    private static async Task UntilAsync(Func<bool> happens)
    {
        while (!happens())
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>While Telegram is down, nobody waits for it, and it can recover.</summary>
    [Fact]
    public async Task After_many_failures_nobody_is_asked_for_a_while()
    {
        await using var copy = server.Start();
        for (var i = 0; i < 10; i++)
        {
            await FailAsync();
        }

        var (number, _) = await FailAsync();

        Assert.Equal(0, PretendTelegram.Shared.QuestionsAbout(number));
        Assert.Equal("Telegram Failed 0.0000", await RecordOfAsync(number));

        async Task<(string Number, Answer Answer)> FailAsync()
        {
            var number = Browser.NewNumber();
            PretendTelegram.Shared.Treat(number, TelegramMood.Down);
            var answer = await new Browser(copy.Http).AskForCodeAsync(number);
            Assert.Equal("code-not-sent", answer.Problem);
            return (number, answer);
        }
    }

    [Fact]
    public async Task After_a_break_Telegram_is_asked_again()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        for (var i = 0; i < 11; i++)
        {
            var broken = Browser.NewNumber();
            PretendTelegram.Shared.Treat(broken, TelegramMood.Down);
            Assert.Equal("code-not-sent", (await new Browser(copy.Http).AskForCodeAsync(broken)).Problem);
        }

        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal("code-not-sent", (await new Browser(copy.Http).AskForCodeAsync(_number)).Problem);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("code", (await new Browser(copy.Http).AskForCodeAsync(_number)).Step);

        Assert.Equal(1, PretendTelegram.Shared.QuestionsAbout(_number));
    }

    /// <summary>
    /// Nobody knows whether a question that gets such an answer costs money, so each counts for the budget. Asked four times a
    /// minute, a day of that would stop everybody's sign-up.
    /// </summary>
    [Fact]
    public async Task While_Telegram_stays_down_it_is_asked_less_and_less()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var questions = 0;
        for (var minute = 0; minute < 60; minute++)
        {
            for (var i = 0; i < (minute == 0 ? 10 : 1); i++)
            {
                var number = Browser.NewNumber();
                PretendTelegram.Shared.Treat(number, TelegramMood.Down);
                Assert.Equal("code-not-sent", (await new Browser(copy.Http).AskForCodeAsync(number)).Problem);
                questions += PretendTelegram.Shared.QuestionsAbout(number);
            }

            clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.InRange(questions, 15, 26); // without the longer breaks 70

        // It never waits for longer than five minutes.
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("code", (await new Browser(copy.Http).AskForCodeAsync(_number)).Step);
    }

    [Fact]
    public async Task Each_message_is_written_down_with_what_it_cost_and_a_masked_number()
    {
        await _browser.AskForCodeAsync(_number);

        Assert.Equal("Telegram Sent 0.0100", await RecordOfAsync(_number));
        var message = Assert.Single(PretendTelegram.Shared.MessagesOf(_number));
        var row = await server.AskAsync($"select to_jsonb(m)::text from accounts.sent_messages m where provider_id = '{message.RequestId}'");
        Assert.Contains($"+963••••••{_number[^3..]}", row, StringComparison.Ordinal);
        Assert.DoesNotContain(_number[4..], row, StringComparison.Ordinal);
        Assert.DoesNotMatch($@"\b{message.Code}\b", row);
    }

    [Fact]
    public async Task Telegrams_reports_say_what_became_of_a_message()
    {
        await _browser.AskForCodeAsync(_number);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.Equal(HttpStatusCode.OK, await ReportAsync("delivered", now + 1));
        Assert.Equal("Telegram Delivered 0.0100", await RecordOfAsync(_number));
        Assert.Equal(HttpStatusCode.OK, await ReportAsync("read", now + 2));
        Assert.Equal("Telegram Read 0.0100", await RecordOfAsync(_number));

        // One that comes late, or twice, or within the same second, takes nothing back.
        foreach (var (status, at) in ((string, long)[])[("sent", now), ("delivered", now + 1), ("read", now + 2), ("delivered", now + 2)])
        {
            Assert.Equal(HttpStatusCode.OK, await ReportAsync(status, at));
            Assert.Equal("Telegram Read 0.0100", await RecordOfAsync(_number));
        }

        async Task<HttpStatusCode> ReportAsync(string status, long at)
        {
            using var report = PretendTelegram.Report(BodyOf(_number, status, at), DateTimeOffset.UtcNow);
            using var answer = await server.Http.SendAsync(report, TestContext.Current.CancellationToken);
            return answer.StatusCode;
        }
    }

    [Fact]
    public async Task A_report_counts_only_with_Telegrams_signature_and_a_recent_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        await new Browser(copy.Http).AskForCodeAsync(_number);
        var now = clock.GetUtcNow();
        var body = BodyOf(_number, "read", now.ToUnixTimeSeconds() + 1);

        await AssertRefusedAsync(PretendTelegram.Report(body, now, token: "another"));
        await AssertRefusedAsync(PretendTelegram.Report(body, now - TimeSpan.FromSeconds(301)));
        await AssertRefusedAsync(PretendTelegram.Report(body, now + TimeSpan.FromSeconds(302)));
        await AssertRefusedAsync(Changed(report => report.Content = new StringContent(body.Replace("read", "sent", StringComparison.Ordinal), Encoding.UTF8, "application/json")));
        await AssertRefusedAsync(Changed(report => Replace(report, "X-Request-Timestamp", (now.ToUnixTimeSeconds() - 1).ToString(CultureInfo.InvariantCulture))));
        await AssertRefusedAsync(Changed(report => report.Headers.Remove("X-Request-Timestamp")));
        await AssertRefusedAsync(Changed(report => report.Headers.Remove("X-Request-Signature")));
        await AssertRefusedAsync(Changed(report => Replace(report, "X-Request-Signature", report.Headers.GetValues("X-Request-Signature").Single()[..32])));
        Assert.Equal("Telegram Sent 0.0100", await RecordOfAsync(_number));

        // The same report as it should be, and at the edge of the time.
        clock.Advance(TimeSpan.FromSeconds(299));
        using var good = PretendTelegram.Report(body, now);
        using var answer = await copy.Http.SendAsync(good, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("Telegram Read 0.0100", await RecordOfAsync(_number));

        HttpRequestMessage Changed(Action<HttpRequestMessage> change)
        {
            var report = PretendTelegram.Report(body, now);
            change(report);
            return report;
        }

        static void Replace(HttpRequestMessage report, string header, string value)
        {
            report.Headers.Remove(header);
            report.Headers.Add(header, value);
        }

        async Task AssertRefusedAsync(HttpRequestMessage report)
        {
            using (report)
            {
                using var answer = await copy.Http.SendAsync(report, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
            }
        }
    }

    /// <summary>Telegram repeats a report until it hears that it arrived, so one that is of no use is taken too.</summary>
    [Theory]
    [InlineData("nonsense")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"payload":"0197a0b0c0d0e0f0a0b0c0d0e0f0a0b0","delivery_status":{"status":"read","updated_at":1}}""")]
    [InlineData("""{"payload":"x","delivery_status":{"status":"read","updated_at":99999999999999}}""")]
    public async Task A_report_that_is_of_no_use_is_taken_and_changes_nothing(string body)
    {
        using var report = PretendTelegram.Report(body, DateTimeOffset.UtcNow);
        using var answer = await server.Http.SendAsync(report, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
    }

    private static string BodyOf(string number, string status, long at) =>
        PretendTelegram.BodyOf(PretendTelegram.Shared.MessagesOf(number)[0], status, at);

    /// <summary>
    /// What the newest message to this number came to. The table holds only the last three digits, so this asks for the
    /// newest that ends like this; each test looks right after it sent something.
    /// </summary>
    private Task<string> RecordOfAsync(string number) => server.AskAsync(
        $"""
        select concat_ws(' ', channel, result, cost_usd) from accounts.sent_messages
        where masked_phone = '+963••••••{LastThree.Match(number).Value}' order by id desc limit 1
        """);

    [GeneratedRegex("[0-9]{3}$")]
    private static partial Regex LastThree { get; }
}
