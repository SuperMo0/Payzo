using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Payzo.Server.Tests.Accounts;

/// <summary>From a phone number to an account, and back into it.</summary>
public sealed class SignUpTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Fact]
    public async Task A_new_person_signs_up_and_a_returning_one_signs_in()
    {
        var number = Browser.NewNumber();

        Assert.Equal("phone", (await _browser.GetAsync("/sign-in")).Step);
        Assert.Equal("code", (await _browser.AskForCodeAsync(number)).Step);
        Assert.Equal("choosePin", (await _browser.CheckCodeAsync(Browser.CodesOf(number)[0])).Step);
        Assert.Equal(HttpStatusCode.OK, (await _browser.SignUpAsync("481516")).Status);
        Assert.Equal($"+963••••••{number[^3..]}", (await _browser.GetAsync("/me")).Body.GetProperty("phone").GetString());

        var otherPhone = new Browser(server.Http);
        Assert.Equal("verifyPin", (await otherPhone.ProveAsync(number)).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await otherPhone.SignInAsync("481516")).Status);
        Assert.Equal($"+963••••••{number[^3..]}", (await otherPhone.GetAsync("/me")).Body.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task Somebody_who_does_not_say_they_are_an_adult_gets_no_account()
    {
        var number = Browser.NewNumber();
        await _browser.ProveAsync(number);

        Assert.Equal("adults-only", (await _browser.SignUpAsync(isAdult: false)).Problem);
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsync("/sign-up", new { pin = Browser.Pin })).Status);
        Assert.Equal("choosePin", (await _browser.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task No_step_can_be_skipped()
    {
        Assert.Equal("wrong-step", (await _browser.CheckCodeAsync("123456")).Problem);
        Assert.Equal("wrong-step", (await _browser.AskForNewCodeAsync()).Problem);
        Assert.Equal("wrong-step", (await _browser.SignUpAsync()).Problem);
        Assert.Equal("wrong-step", (await _browser.SignInAsync()).Problem);

        await _browser.AskForCodeAsync(Browser.NewNumber());
        Assert.Equal("wrong-step", (await _browser.SignUpAsync()).Problem);
        Assert.Equal("wrong-step", (await _browser.SignInAsync()).Problem);
    }

    [Fact]
    public async Task A_new_person_cannot_sign_in_nor_a_returning_one_sign_up()
    {
        var number = Browser.NewNumber();
        await _browser.ProveAsync(number);
        Assert.Equal("wrong-step", (await _browser.SignInAsync()).Problem);
        await _browser.SignUpAsync();

        var otherPhone = new Browser(server.Http);
        await otherPhone.ProveAsync(number);
        Assert.Equal("wrong-step", (await otherPhone.SignUpAsync("999111")).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await otherPhone.SignInAsync()).Status); // still with the first PIN
    }

    [Fact]
    public async Task Signing_up_twice_at_the_same_moment_makes_one_account()
    {
        for (var round = 0; round < 5; round++)
        {
            var number = Browser.NewNumber();
            Browser[] phones = [new(server.Http), new(server.Http), new(server.Http)];
            foreach (var phone in phones)
            {
                await phone.ProveAsync(number);
            }

            var answers = await Task.WhenAll(phones.Select(phone => phone.SignUpAsync()));

            Assert.Single(answers, answer => answer.Status == HttpStatusCode.OK);
            Assert.Equal(2, answers.Count(answer => answer.Problem == "wrong-step"));
            Assert.Single(phones, phone => phone.Cookies.ContainsKey(Browser.SessionCookie));
        }
    }

    /// <summary>One phone is one session, however often it asked. Each answer replaces the key of the one before.</summary>
    [Fact]
    public async Task Signing_in_twice_at_the_same_moment_opens_one_session()
    {
        for (var round = 0; round < 4; round++)
        {
            var number = await new Browser(server.Http).SignUpWithNewNumberAsync(); // each may type ten PINs a minute
            var phone = new Browser(server.Http);
            await phone.ProveAsync(number);
            Browser[] requests = [phone.Copy(), phone.Copy(), phone.Copy()];

            var answers = await Task.WhenAll(requests.Select(request => request.SignInAsync()));

            Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NoContent, answer.Status));
            Assert.Single(await Task.WhenAll(requests.Select(request => request.GetAsync("/me"))), answer => answer.Status == HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task When_the_answer_got_lost_the_same_PIN_works_again_without_a_new_code()
    {
        var number = Browser.NewNumber();
        await _browser.ProveAsync(number);
        var beforeTheAnswer = _browser.Copy();
        await _browser.SignUpAsync();

        Assert.Equal("wrong-step", (await beforeTheAnswer.SignUpAsync()).Problem);
        Assert.Equal("verifyPin", (await beforeTheAnswer.GetAsync("/sign-in")).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await beforeTheAnswer.SignInAsync()).Status);
    }

    /// <summary>Otherwise, whoever knows the PIN and had the phone once would never need the phone again.</summary>
    [Fact]
    public async Task Signing_in_again_gives_no_more_time_to_do_so()
    {
        await _browser.ProveAsync(Browser.NewNumber());
        var before = _browser.Copy();
        await _browser.SignUpAsync();
        var redis = server.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var attempt = $"sign-in:{Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(before.Cookies[Browser.SignInCookie])))}";
        Assert.InRange((await redis.KeyTimeToLiveAsync(attempt))!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));

        await redis.KeyExpireAsync(attempt, TimeSpan.FromSeconds(10)); // most of the minute is over
        Assert.Equal(HttpStatusCode.NoContent, (await before.Copy().SignInAsync()).Status);
        Assert.InRange((await redis.KeyTimeToLiveAsync(attempt)) ?? TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromSeconds(10));

        await Task.Delay(TimeSpan.FromSeconds(11), TestContext.Current.CancellationToken);
        Assert.Equal("wrong-step", (await before.SignInAsync()).Problem);
    }

    [Fact]
    public async Task Going_back_to_the_number_starts_over_only_for_another_number()
    {
        var first = Browser.NewNumber();
        var second = Browser.NewNumber();
        await _browser.ProveAsync(first);

        Assert.Equal("choosePin", (await _browser.AskForCodeAsync(first)).Step);
        Assert.Single(Browser.CodesOf(first));

        var before = _browser.Copy();
        Assert.Equal("code", (await _browser.AskForCodeAsync(second)).Step);
        Assert.Equal("wrong-step", (await _browser.SignUpAsync()).Problem);
        Assert.Equal("phone", (await before.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task A_sign_in_that_stopped_halfway_ends_by_itself()
    {
        await _browser.ProveAsync(Browser.NewNumber());

        var redis = server.Services.GetRequiredService<IConnectionMultiplexer>();
        await foreach (var key in redis.GetServers()[0].KeysAsync())
        {
            var left = await redis.GetDatabase().KeyTimeToLiveAsync(key);
            if (left is null && !await redis.GetDatabase().KeyExistsAsync(key))
            {
                continue; // another test has used it up since we looked
            }

            // The limits of a day need a day. They hold neither a number nor a code.
            var isOfADay = ((string[])["rate-limit:", "received-codes:", "receipt:"]).Any(start => key.ToString().StartsWith(start, StringComparison.Ordinal));
            Assert.InRange(left ?? TimeSpan.MaxValue, TimeSpan.Zero, isOfADay ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
        }
    }
}
