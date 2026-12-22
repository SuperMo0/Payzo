using System.Net;

namespace Payzo.Server.Tests.Accounts;

/// <summary>SMS is built and tested, and off. When it is on, it comes after Telegram.</summary>
public sealed class SmsTests(PayzoServer server) : IAsyncLifetime
{
    private readonly string _number = Browser.NewNumber();
    private PretendInfobip _infobip = null!;
    private PayzoServer.RunningServer _server = null!;

    private (string Name, string Value)[] Settings =>
    [
        ("SignIn:Sms:Address", _infobip.Address),
        ("SignIn:Sms:ApiKey", PretendInfobip.ApiKey),
    ];

    public async ValueTask InitializeAsync()
    {
        _infobip = await PretendInfobip.StartAsync();
        _server = server.Start(settings: [("SignIn:Sms:IsOn", "true"), .. Settings]);
    }

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        await _infobip.DisposeAsync();
    }

    [Fact]
    public async Task It_is_off_until_somebody_switches_it_on()
    {
        await using var copy = server.Start(settings: Settings);
        PretendTelegram.Shared.Treat(_number, TelegramMood.NoTelegram);

        Assert.Equal("number-without-telegram", (await new Browser(copy.Http).AskForCodeAsync(_number)).Problem);

        Assert.Empty(_infobip.MessagesOf(_number));
    }

    [Theory]
    [InlineData(TelegramMood.NoTelegram)]
    [InlineData(TelegramMood.Down)]
    public async Task Whoever_Telegram_cannot_reach_gets_an_SMS(TelegramMood mood)
    {
        PretendTelegram.Shared.Treat(_number, mood);
        var browser = new Browser(_server.Http);

        var answer = await browser.AskForCodeAsync(_number);

        Assert.Equal("sms", answer.Body.GetProperty("channel").GetString());
        Assert.Equal(["telegram", "sms"], answer.Body.GetProperty("channels").EnumerateArray().Select(channel => channel.GetString()));
        var message = Assert.Single(_infobip.MessagesOf(_number));
        Assert.Equal(("Payzo", 5), (message.Sender, message.ValidForMinutes));
        Assert.Equal("Sms Sent 0.3500", await server.AskAsync(
            $"select concat_ws(' ', channel, result, cost_usd) from accounts.sent_messages where provider_id = '{message.MessageId}'"));
        Assert.Equal("sms", (await browser.GetAsync("/sign-in")).Body.GetProperty("channel").GetString());
        Assert.Equal("choosePin", (await browser.CheckCodeAsync(message.Text[^6..])).Step);
    }

    [Theory]
    [InlineData("ar", "رمز بايزو: 123456\nلا تعطه لأحد. اكتبه فقط في:\n@payzo.example #123456")]
    [InlineData("en", "Payzo code: 123456\nNever give it to anyone, not even us. Type it only at:\n@payzo.example #123456")]
    public async Task The_SMS_warns_against_passing_the_code_on_and_fits_into_one(string language, string expected)
    {
        PretendTelegram.Shared.Treat(_number, TelegramMood.NoTelegram);
        await new Browser(_server.Http) { Headers = { ["Accept-Language"] = language } }.AskForCodeAsync(_number);

        var text = Assert.Single(_infobip.MessagesOf(_number)).Text;

        Assert.Equal(expected, text.Replace(text[^6..], "123456", StringComparison.Ordinal));
        Assert.InRange(text.Length, 1, language == "ar" ? 70 : 160);
    }

    [Fact]
    public async Task Whoever_has_Telegram_gets_no_SMS()
    {
        Assert.Equal("telegram", (await new Browser(_server.Http).AskForCodeAsync(_number)).Body.GetProperty("channel").GetString());

        Assert.Single(Browser.CodesOf(_number));
        Assert.Empty(_infobip.MessagesOf(_number));
    }

    [Fact]
    public async Task If_the_SMS_fails_too_the_person_can_try_again()
    {
        PretendTelegram.Shared.Treat(_number, TelegramMood.NoTelegram);
        _infobip.Refuses = true;
        Assert.Equal("code-not-sent", (await new Browser(_server.Http).AskForCodeAsync(_number)).Problem);

        _infobip.Refuses = false;
        Assert.Equal("code", (await new Browser(_server.Http).AskForCodeAsync(_number)).Step);
    }

    /// <summary>Only a clear no is free. After anything else, the message may be on its way, and on our bill.</summary>
    [Theory]
    [InlineData(false, "Sms Failed 0.0000")]
    [InlineData(true, "Sms Failed 0.3500")]
    public async Task An_SMS_that_nobody_can_say_anything_about_counts_as_paid(bool isBroken, string expected)
    {
        PretendTelegram.Shared.Treat(_number, TelegramMood.NoTelegram);
        (_infobip.IsBroken, _infobip.Refuses) = (isBroken, !isBroken);

        Assert.Equal("code-not-sent", (await new Browser(_server.Http).AskForCodeAsync(_number)).Problem);

        Assert.Equal(expected, await server.AskAsync(
            $"select concat_ws(' ', channel, result, cost_usd) from accounts.sent_messages where channel = 'Sms' and masked_phone = '+963••••••{_number[^3..]}' order by id desc limit 1"));
    }

    /// <summary>The budget counts money: this one has room for a hundred messages in Telegram, or for two SMS.</summary>
    [Fact]
    public async Task An_SMS_uses_up_as_much_of_the_budget_as_it_costs()
    {
        await using var copy = server.Start(
            settings: [("SignIn:Sms:IsOn", "true"), .. Settings, ("SignIn:DailyBudgetUsd", "1.00"), server.RedisOfItsOwn]);
        for (var i = 0; i < 3; i++)
        {
            var number = Browser.NewNumber();
            PretendTelegram.Shared.Treat(number, TelegramMood.NoTelegram);
            var answer = await new Browser(copy.Http).AskForCodeAsync(number);
            Assert.Equal(i < 2 ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, answer.Status);
        }

        Assert.Equal("telegram", (await new Browser(copy.Http).AskForCodeAsync(_number)).Body.GetProperty("channel").GetString());
    }

    [Theory]
    [InlineData("SignIn:Sms:ApiKey", "", "SignIn:Sms:ApiKey is missing")]
    [InlineData("SignIn:Sms:Address", "", "SignIn:Sms:Address is missing or doesn't start with https")]
    [InlineData("SignIn:Sms:Address", "http://sms.example/", "SignIn:Sms:Address is missing or doesn't start with https")]
    // Then no new person could ever get an SMS, and nobody would know why.
    [InlineData("SignIn:DailyBudgetUsd", "0.40", "SignIn:Sms:PriceUsd is 0.35, and of SignIn:DailyBudgetUsd only 0.32 is for sign-up")]
    public async Task Switched_on_halfway_the_server_does_not_start(string setting, string value, string reason)
    {
        Assert.Contains(
            reason,
            await server.RefusesToStartAsync([("SignIn:Sms:IsOn", "true"), .. Settings, (setting, value)]),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SMS_can_never_be_the_only_way()
    {
        var printed = await server.RefusesToStartAsync(
            [("ASPNETCORE_ENVIRONMENT", "Development"), ("SignIn:CodeSender", "DeveloperInbox"), ("SignIn:Sms:IsOn", "true"), .. Settings]);

        Assert.Contains("SignIn:Sms:IsOn needs Telegram too: SMS can't be the only way", printed, StringComparison.Ordinal);
    }
}
