using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;

namespace Payzo.Server.Tests.Accounts;

/// <summary>A code has 6 digits, lasts 5 minutes, allows 5 tries and works once.</summary>
public sealed class CodeTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);
    private readonly string _number = Browser.NewNumber();

    [Fact]
    public async Task A_code_has_six_digits()
    {
        await _browser.AskForCodeAsync(_number);

        Assert.Matches("^[0-9]{6}$", Assert.Single(await _browser.CodesOfAsync(_number)));
    }

    [Fact]
    public async Task A_code_lasts_five_minutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var onTime = new Browser(copy.Http);
        var tooLate = new Browser(copy.Http);
        var late = Browser.NewNumber();
        await onTime.AskForCodeAsync(_number);
        await tooLate.AskForCodeAsync(late);

        clock.Advance(TimeSpan.FromSeconds(299));
        Assert.Equal("choosePin", (await onTime.CheckCodeAsync((await onTime.CodesOfAsync(_number))[0])).Step);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("unusable-code", (await tooLate.CheckCodeAsync((await tooLate.CodesOfAsync(late))[0])).Problem);
        Assert.Equal("code", (await tooLate.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task After_five_wrong_tries_even_the_right_code_does_not_work()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("wrong-code", (await _browser.CheckCodeAsync(Wrong(code, i))).Problem);
        }

        Assert.Equal("unusable-code", (await _browser.CheckCodeAsync(code)).Problem);
    }

    [Fact]
    public async Task The_fifth_try_may_still_be_right()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        for (var i = 0; i < 4; i++)
        {
            await _browser.CheckCodeAsync(Wrong(code, i));
        }

        Assert.Equal("choosePin", (await _browser.CheckCodeAsync(code)).Step);
    }

    [Fact]
    public async Task Guessing_many_times_at_the_same_moment_gives_no_extra_tries()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        var guesses = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => _browser.Copy().CheckCodeAsync(Wrong(code, i))));

        Assert.Equal(5, guesses.Count(guess => guess.Problem == "wrong-code"));
        Assert.Equal(35, guesses.Count(guess => guess.Problem == "unusable-code"));
    }

    [Fact]
    public async Task Of_many_requests_with_the_right_code_at_the_same_moment_one_wins()
    {
        // Not more than there are tries, so that using the code up is all that can stop the others.
        for (var round = 0; round < 10; round++)
        {
            var browser = new Browser(server.Http);
            var number = Browser.NewNumber();
            await browser.AskForCodeAsync(number);
            var code = (await browser.CodesOfAsync(number))[0];

            var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => browser.Copy().CheckCodeAsync(code)));

            Assert.Single(answers, answer => answer.Step == "choosePin");
            Assert.All(answers.Where(answer => answer.Step is null), answer => Assert.Contains(answer.Problem, (string[])["unusable-code", "wrong-step"]));
        }
    }

    [Fact]
    public async Task A_code_works_once()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        Assert.Equal("choosePin", (await _browser.CheckCodeAsync(code)).Step);
        Assert.Equal("wrong-step", (await _browser.CheckCodeAsync(code)).Problem);
    }

    [Fact]
    public async Task A_new_code_replaces_the_old_one_and_gives_new_tries()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        await browser.AskForCodeAsync(_number);
        var old = (await browser.CodesOfAsync(_number))[0];
        for (var i = 0; i < 4; i++)
        {
            await browser.CheckCodeAsync(Wrong(old, i));
        }

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(30, (await browser.PostAsync("/sign-in/new-code")).Body.GetProperty("resendInSeconds").GetInt32());

        var codes = await browser.CodesOfAsync(_number);
        Assert.Equal(2, codes.Length);
        if (codes[0] != old) // one time in a million they are the same
        {
            Assert.Equal("wrong-code", (await browser.CheckCodeAsync(old)).Problem);
        }

        Assert.Equal("choosePin", (await browser.CheckCodeAsync(codes[0])).Step);
    }

    [Fact]
    public async Task Another_code_can_be_sent_after_half_a_minute()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        Assert.Equal(30, (await browser.AskForCodeAsync(_number)).Body.GetProperty("resendInSeconds").GetInt32());

        // Too early, in both ways to ask: the answer says how long to wait, and nothing is sent.
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(1, (await browser.PostAsync("/sign-in/new-code")).Body.GetProperty("resendInSeconds").GetInt32());
        Assert.Equal(1, (await browser.AskForCodeAsync(_number)).Body.GetProperty("resendInSeconds").GetInt32());
        Assert.Single(await browser.CodesOfAsync(_number));

        // Then once, also for somebody who taps many times.
        clock.Advance(TimeSpan.FromSeconds(1));
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => browser.Copy().PostAsync("/sign-in/new-code")));
        Assert.Equal(2, (await browser.CodesOfAsync(_number)).Length);
    }

    [Fact]
    public async Task A_number_gets_five_codes_an_hour()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var strangers = Enumerable.Range(0, 20).Select(_ => new Browser(copy.Http));

        var answers = await Task.WhenAll(strangers.Select(stranger => stranger.AskForCodeAsync(_number)));

        Assert.Equal(5, answers.Count(answer => answer.Step == "code"));
        var refused = answers.First(answer => answer.Step is null);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-codes", "3600"), (refused.Status, refused.Problem, refused.RetryAfter));
        Assert.Equal(5, (await new Browser(copy.Http).CodesOfAsync(_number)).Length);

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("code", (await new Browser(copy.Http).AskForCodeAsync(_number)).Step);
    }

    [Fact]
    public async Task A_stranger_with_the_same_number_can_neither_use_up_nor_replace_the_owners_code()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        var stranger = new Browser(server.Http);
        await stranger.AskForCodeAsync(_number);
        for (var i = 0; i < 6; i++)
        {
            await stranger.CheckCodeAsync(Wrong(code, i));
        }

        // Nor does the owner's code work for somebody who overheard it, in another browser.
        Assert.NotEqual("choosePin", (await stranger.CheckCodeAsync(code)).Step);
        Assert.Equal("choosePin", (await _browser.CheckCodeAsync(code)).Step);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("١٢٣٤٥٦")] // the app sends our own digits
    public async Task What_is_not_a_code_uses_up_no_try(string typed)
    {
        await _browser.AskForCodeAsync(_number);
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _browser.CheckCodeAsync(typed)).Status);
        }

        Assert.Equal("choosePin", (await _browser.CheckCodeAsync((await _browser.CodesOfAsync(_number))[0])).Step);
    }

    [Fact]
    public async Task Redis_holds_neither_the_code_nor_the_number()
    {
        await _browser.AskForCodeAsync(_number);
        var code = (await _browser.CodesOfAsync(_number))[0];

        var redis = server.Services.GetRequiredService<IConnectionMultiplexer>();
        var kept = new List<string>();
        await foreach (var key in redis.GetServers()[0].KeysAsync())
        {
            if (key != "developer-inbox") // which is there to show them
            {
                var values = await redis.GetDatabase().KeyTypeAsync(key) == RedisType.Hash
                    ? await redis.GetDatabase().HashValuesAsync(key)
                    : await redis.GetDatabase().SortedSetRangeByRankAsync(key);
                kept.AddRange([key.ToString(), .. values.Select(value => Encoding.Latin1.GetString((byte[])value!))]);
            }
        }

        Assert.Contains(kept, value => value.StartsWith("sign-in:", StringComparison.Ordinal));
        Assert.DoesNotContain(kept, value => value.Contains(_number[4..], StringComparison.Ordinal));
        Assert.DoesNotContain(kept, value => value == code);
    }

    /// <summary>A code that is certainly wrong.</summary>
    private static string Wrong(string code, int number) => $"{(int.Parse(code, CultureInfo.InvariantCulture) + 1 + number) % 1_000_000:D6}";
}
