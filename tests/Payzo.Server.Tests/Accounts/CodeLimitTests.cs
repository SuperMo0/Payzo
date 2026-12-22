using System.Globalization;
using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Codes are limited for each number, each phone and each network. The limits stop floods and guessing, but nobody can
/// use them to keep somebody else out.
/// </summary>
public sealed class CodeLimitTests(PayzoServer server) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(StartOfADay);
    private readonly string _number = Browser.NewNumber();
    private PayzoServer.RunningServer _server = null!;

    public ValueTask InitializeAsync()
    {
        _server = server.Start(_clock);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task A_number_gets_ten_codes_a_day_also_where_two_hours_meet()
    {
        _clock.Advance(TimeSpan.FromMinutes(59));
        await StrangersAskAsync(5);
        Assert.Equal(("too-many-codes", "60"), await AskAgainAsync());

        _clock.Advance(TimeSpan.FromMinutes(1));
        await StrangersAskAsync(5);
        // Not until the next hour, but until the next day.
        Assert.Equal(("too-many-codes", $"{23 * 3600}"), await AskAgainAsync());
        Assert.Equal(10, Browser.CodesOf(_number).Length);

        _clock.Advance(TimeSpan.FromHours(23));
        await StrangersAskAsync(1);
    }

    [Fact]
    public async Task A_stranger_cannot_keep_somebody_from_signing_in_on_their_own_phone()
    {
        var phone = NewBrowser();
        var number = await phone.SignUpWithNewNumberAsync();
        await phone.SignOutAsync();
        await UseEverythingUpAsync(number);
        Assert.Equal("too-many-codes", (await NewBrowser().AskForCodeAsync(number)).Problem);

        Assert.Equal("verifyPin", (await phone.ProveAsync(number)).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SignInAsync()).Status);
    }

    [Fact]
    public async Task Nor_on_a_new_phone_because_the_strangers_codes_arrive_at_the_owner()
    {
        var number = await NewBrowser().SignUpWithNewNumberAsync();
        await UseEverythingUpAsync(number);
        var newPhone = NewBrowser();
        Assert.Equal("too-many-codes", (await newPhone.AskForCodeAsync(number)).Problem);
        var fromAStranger = Browser.CodesOf(number)[2];

        var asked = await newPhone.AskForCodeAsync(number, receivedCode: fromAStranger);

        // That code opened nothing itself. It only brought a new one, for this browser.
        Assert.Equal("code", asked.Step);
        Assert.Equal("verifyPin", (await newPhone.CheckCodeAsync(Browser.CodesOf(number)[0])).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await newPhone.SignInAsync()).Status);
    }

    [Fact]
    public async Task A_code_that_somebody_received_brings_one_other_and_a_made_up_one_brings_none()
    {
        await UseEverythingUpAsync(_number);
        var received = Browser.CodesOf(_number)[0];
        var before = Browser.CodesOf(_number).Length;

        Assert.Equal("wrong-received-code", (await NewBrowser().AskForCodeAsync(_number, receivedCode: NotAmong(Browser.CodesOf(_number)))).Problem);
        Assert.Equal("wrong-received-code", (await NewBrowser().AskForCodeAsync(Browser.NewNumber(), receivedCode: received)).Problem);
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => NewBrowser().AskForCodeAsync(_number, receivedCode: received)));

        Assert.Single(answers, answer => answer.Step == "code");
        Assert.Equal(4, answers.Count(answer => answer.Problem == "wrong-received-code"));
        Assert.Equal(before + 1, Browser.CodesOf(_number).Length);

        // If the new one can't be sent, the old one can be used again.
        var another = Browser.CodesOf(_number)[2]; // the two after it are the new one and the one that brought it
        PretendTelegram.Shared.Treat(_number, TelegramMood.Down);
        Assert.Equal("code-not-sent", (await NewBrowser().AskForCodeAsync(_number, receivedCode: another)).Problem);
        PretendTelegram.Shared.Treat(_number, TelegramMood.Fine);
        Assert.Equal("code", (await NewBrowser().AskForCodeAsync(_number, receivedCode: another)).Step);

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal("code", (await NewBrowser().AskForCodeAsync(_number)).Step);
    }

    [Fact]
    public async Task Wrong_guesses_count_across_new_codes()
    {
        var browser = NewBrowser();
        await browser.AskForCodeAsync(_number);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("wrong-code", (await browser.CheckCodeAsync(NotAmong(Browser.CodesOf(_number)))).Problem);
        }

        _clock.Advance(TimeSpan.FromSeconds(30));
        await browser.AskForNewCodeAsync();
        Assert.Equal("wrong-code", (await browser.CheckCodeAsync(NotAmong(Browser.CodesOf(_number)))).Problem);
        // The fifth of all, and the second at this code.
        Assert.Equal("unusable-code", (await browser.CheckCodeAsync(NotAmong(Browser.CodesOf(_number)))).Problem);
        Assert.Equal("unusable-code", (await browser.CheckCodeAsync(Browser.CodesOf(_number)[0])).Problem);

        // Neither this browser nor another one gets a new code, and with it new tries.
        _clock.Advance(TimeSpan.FromSeconds(30));
        var refused = await browser.AskForNewCodeAsync();
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-wrong-codes", "3540"), (refused.Status, refused.Problem, refused.RetryAfter));
        Assert.Equal("too-many-wrong-codes", (await NewBrowser().AskForCodeAsync(_number)).Problem);
        Assert.Equal(2, Browser.CodesOf(_number).Length);

        // But whoever holds the phone does, at once.
        Assert.Equal("code", (await browser.AskForNewCodeAsync(receivedCode: Browser.CodesOf(_number)[0])).Step);
        Assert.Equal("choosePin", (await browser.CheckCodeAsync(Browser.CodesOf(_number)[0])).Step);
    }

    /// <summary>With five codes of five tries each, somebody could otherwise guess 25 times an hour.</summary>
    [Fact]
    public async Task Guesses_spread_over_several_codes_get_one_try_for_each_and_no_more()
    {
        var browsers = Enumerable.Range(0, 5).Select(_ => NewBrowser()).ToArray();
        foreach (var browser in browsers)
        {
            await browser.AskForCodeAsync(_number);
        }

        var codes = Browser.CodesOf(_number).Reverse().ToArray(); // in the order of the browsers
        for (var i = 0; i < 5; i++)
        {
            await browsers[0].CheckCodeAsync(NotAmong(codes));
        }

        for (var i = 1; i < 4; i++)
        {
            Assert.Equal("unusable-code", (await browsers[i].CheckCodeAsync(NotAmong(codes))).Problem);
            Assert.Equal("unusable-code", (await browsers[i].CheckCodeAsync(codes[i])).Problem);
        }

        // The one that wasn't guessed at yet still works: it could be the owner's.
        Assert.Equal("choosePin", (await browsers[4].CheckCodeAsync(codes[4])).Step);
    }

    [Fact]
    public async Task Many_guesses_at_the_same_moment_over_several_codes_get_no_extra_tries()
    {
        var browsers = Enumerable.Range(0, 5).Select(_ => NewBrowser()).ToArray();
        foreach (var browser in browsers)
        {
            await browser.AskForCodeAsync(_number);
        }

        var wrong = NotAmong(Browser.CodesOf(_number));
        // Three at each code, so every code by itself has two left.
        await Task.WhenAll(browsers.SelectMany(browser => Enumerable.Range(0, 3).Select(_ => browser.Copy().CheckCodeAsync(wrong))));

        var codes = Browser.CodesOf(_number).Reverse().ToArray();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("unusable-code", (await browsers[i].CheckCodeAsync(codes[i])).Problem);
        }
    }

    /// <summary>
    /// If the owner's own codes counted for strangers, the next stranger would get fewer than for any other number, and
    /// know that somebody here uses Payzo.
    /// </summary>
    [Fact]
    public async Task What_the_owner_used_up_does_not_show_for_strangers()
    {
        var owner = NewBrowser();
        await owner.AskForCodeAsync(_number);
        await owner.CheckCodeAsync(NotAmong(Browser.CodesOf(_number)));
        _clock.Advance(TimeSpan.FromSeconds(30));
        await owner.AskForNewCodeAsync();
        await owner.CheckCodeAsync(NotAmong(Browser.CodesOf(_number)));
        Assert.Equal("choosePin", (await owner.CheckCodeAsync(Browser.CodesOf(_number)[0])).Step);
        await owner.SignUpAsync();

        var untouched = Browser.NewNumber();
        foreach (var number in (string[])[_number, untouched])
        {
            var stranger = NewBrowser();
            for (var i = 0; i < 4; i++)
            {
                await NewBrowser().AskForCodeAsync(number);
            }

            Assert.Equal("code", (await stranger.AskForCodeAsync(number)).Step);
            Assert.Equal("too-many-codes", (await NewBrowser().AskForCodeAsync(number)).Problem);
            var wrong = NotAmong(Browser.CodesOf(number));
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal("wrong-code", (await stranger.CheckCodeAsync(wrong)).Problem);
            }

            Assert.Equal("unusable-code", (await stranger.CheckCodeAsync(wrong)).Problem);
        }
    }

    /// <summary>
    /// The owner taps many times, with wrong codes and the right one, and both copies of the server hear of it at the
    /// same moment. All of it has to be gone from the strangers' count, or they would notice.
    /// </summary>
    [Fact]
    public async Task Nor_does_what_the_owner_did_many_times_at_the_same_moment()
    {
        await using var other = server.Start(_clock);
        for (var round = 0; round < 10; round++)
        {
            var number = Browser.NewNumber();
            var owner = NewBrowser();
            await owner.AskForCodeAsync(number);
            var code = Browser.CodesOf(number)[0];
            var wrong = NotAmong([code]);

            var answers = await Task.WhenAll(((string[])[wrong, wrong, code, wrong, wrong])
                .Select((typed, i) => owner.Copy(i % 2 == 0 ? _server.Http : other.Http).CheckCodeAsync(typed)));
            Assert.Single(answers, answer => answer.Step == "choosePin");

            var stranger = NewBrowser();
            await StrangersAskAsync(4, number);
            Assert.Equal("code", (await stranger.AskForCodeAsync(number)).Step);
            Assert.Equal("too-many-codes", (await NewBrowser().AskForCodeAsync(number)).Problem);
            wrong = NotAmong(Browser.CodesOf(number));
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal("wrong-code", (await stranger.CheckCodeAsync(wrong)).Problem);
            }

            Assert.Equal("unusable-code", (await stranger.CheckCodeAsync(wrong)).Problem);
        }
    }

    /// <summary>Such as somebody from the family, who signed in with this number on phones of their own.</summary>
    [Fact]
    public async Task Whoever_held_the_phone_once_cannot_keep_its_owner_out_either()
    {
        var owner = NewBrowser();
        await owner.ProveAsync(_number);
        var others = new List<Browser>();
        for (var i = 0; i < 3; i++)
        {
            var other = NewBrowser();
            await other.ProveAsync(_number);
            others.Add(Again(other));
        }

        foreach (var other in others)
        {
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal("code", (await Again(other).AskForCodeAsync(_number)).Step);
            }

            Assert.Equal("too-many-codes", (await Again(other).AskForCodeAsync(_number)).Problem);
        }

        await StrangersAskAsync(5);

        Assert.Equal("choosePin", (await Again(owner).ProveAsync(_number)).Step);

        // The same phone, which starts over.
        static Browser Again(Browser browser)
        {
            var again = browser.Copy();
            again.Cookies.Remove(Browser.SignInCookie);
            return again;
        }
    }

    [Fact]
    public async Task One_phone_can_ask_for_ten_codes_an_hour_and_twenty_a_day()
    {
        var phone = NewBrowser();
        for (var hour = 0; hour < 2; hour++)
        {
            for (var i = 0; i < 10; i++)
            {
                Assert.Equal("code", (await phone.AskForCodeAsync(Browser.NewNumber())).Step);
            }

            var refused = await phone.AskForCodeAsync(Browser.NewNumber());
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.Status);
            Assert.Equal("too-many-codes-from-here", refused.Problem);
            Assert.Equal(hour == 0 ? "3600" : $"{23 * 3600}", refused.RetryAfter);
            _clock.Advance(TimeSpan.FromHours(1));
        }

        Assert.Equal("too-many-codes-from-here", (await phone.AskForCodeAsync(Browser.NewNumber())).Problem);
        Assert.Equal("code", (await NewBrowser().AskForCodeAsync(Browser.NewNumber())).Step);
    }

    /// <summary>Each answer tells a stranger something about a number, so asking around has to be slow.</summary>
    [Fact]
    public async Task Asking_which_numbers_have_Telegram_counts_too()
    {
        var phone = NewBrowser();
        for (var i = 0; i < 10; i++)
        {
            var number = Browser.NewNumber();
            PretendTelegram.Shared.Treat(number, TelegramMood.NoTelegram);
            Assert.Equal("number-without-telegram", (await phone.AskForCodeAsync(number)).Problem);
        }

        Assert.Equal("too-many-codes-from-here", (await phone.AskForCodeAsync(Browser.NewNumber())).Problem);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.8")]
    [InlineData("2001:db8:0:ab00::1", "2001:db8:0:ac00::1")]
    public async Task Whoever_deletes_their_cookies_still_counts_with_their_network(string address, string another)
    {
        await using var copy = server.Start(_clock, ("SignIn:CodesPerNetworkAnHour", "3"), server.RedisOfItsOwn);
        var known = From(address);
        var number = await known.SignUpWithNewNumberAsync();
        await From(address.Replace("::1", "::ffff:2", StringComparison.Ordinal)).AskForCodeAsync(Browser.NewNumber()); // the same network
        await From($"198.51.100.1, {address}").AskForCodeAsync(Browser.NewNumber()); // names another one in front of its own

        var refused = await From(address).AskForCodeAsync(Browser.NewNumber());

        Assert.Equal(("too-many-codes-from-here", "3600"), (refused.Problem, refused.RetryAfter));
        Assert.Equal("code", (await From(another).AskForCodeAsync(Browser.NewNumber())).Step);
        // Half a city can share that address. Whoever signed in before doesn't notice.
        Assert.Equal("code", (await known.AskForCodeAsync(number)).Step);

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("code", (await From(address).AskForCodeAsync(Browser.NewNumber())).Step);

        Browser From(string address) => new(copy.Http) { Headers = { ["X-Forwarded-For"] = address } };
    }

    /// <summary>
    /// Behind a load balancer that nobody told Caddy about, everybody would seem to come from one address of our own
    /// network. That must not count.
    /// </summary>
    [Theory]
    [InlineData("10.4.0.9")]
    [InlineData("172.18.0.1")]
    [InlineData("::1")]
    [InlineData("fd00::1")]
    public async Task An_address_that_is_not_on_the_internet_has_no_limit(string address)
    {
        await using var copy = server.Start(_clock, ("SignIn:CodesPerNetworkAnHour", "1"), server.RedisOfItsOwn);
        for (var i = 0; i < 3; i++)
        {
            var browser = new Browser(copy.Http) { Headers = { ["X-Forwarded-For"] = address } };
            Assert.Equal("code", (await browser.AskForCodeAsync(Browser.NewNumber())).Step);
        }
    }

    /// <summary>The cookie of a phone is readable by nobody, and a changed one is a new phone's.</summary>
    [Fact]
    public async Task The_cookie_of_a_phone_says_nothing_and_cannot_be_made_up()
    {
        var phone = NewBrowser();
        var number = await phone.SignUpWithNewNumberAsync();
        await phone.SignOutAsync();
        Assert.Matches(@"^[A-Za-z0-9_-]{43}\.[0-9A-F]{32}$", phone.Cookies[Browser.DeviceCookie]);
        await UseEverythingUpAsync(number);

        var mark = phone.Cookies[Browser.DeviceCookie].Split('.')[1];
        foreach (var madeUp in (string[])
            [
                $"{new string('A', 43)}.{mark}", // the mark of another phone
                $"{phone.Cookies[Browser.DeviceCookie].Split('.')[0]}.{new string('A', 32)}",
                $"{phone.Cookies[Browser.DeviceCookie]}x",
                "nonsense",
            ])
        {
            var thief = NewBrowser();
            thief.Cookies[Browser.DeviceCookie] = madeUp;
            Assert.Equal("too-many-codes", (await thief.AskForCodeAsync(number)).Problem);
        }
    }

    private Browser NewBrowser() => new(_server.Http);

    /// <summary>Everything that strangers can get for a number in one day.</summary>
    private async Task UseEverythingUpAsync(string number)
    {
        for (var hour = 0; hour < 2; hour++)
        {
            await StrangersAskAsync(5, number);
            _clock.Advance(TimeSpan.FromHours(1));
        }
    }

    private async Task StrangersAskAsync(int times, string? number = null)
    {
        for (var i = 0; i < times; i++)
        {
            Assert.Equal("code", (await NewBrowser().AskForCodeAsync(number ?? _number)).Step);
        }
    }

    private async Task<(string? Problem, string? RetryAfter)> AskAgainAsync()
    {
        var answer = await NewBrowser().AskForCodeAsync(_number);
        return (answer.Problem, answer.RetryAfter);
    }

    private static string NotAmong(string[] codes) =>
        Enumerable.Range(0, codes.Length + 1).Select(code => code.ToString("D6", CultureInfo.InvariantCulture)).First(code => !codes.Contains(code));

    /// <summary>Limits are counted for each hour and each day of the clock.</summary>
    private static DateTimeOffset StartOfADay => new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
}
