using System.Net;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace Payzo.Server.Tests.Accounts;

/// <summary>The PIN: which ones are refused, and how often somebody may guess.</summary>
public sealed class PinTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Theory]
    [InlineData("000000")]
    [InlineData("123456")]
    [InlineData("654321")]
    [InlineData("234567")]
    [InlineData("890123")]
    [InlineData("121212")]
    [InlineData("111222")]
    [InlineData("112233")]
    [InlineData("123123")]
    [InlineData("123321")]
    [InlineData("454545")]
    [InlineData("147258")]
    [InlineData("159753")]
    public async Task An_obvious_PIN_is_refused(string pin)
    {
        await _browser.ProveAsync(Browser.NewNumber());

        Assert.Equal("obvious-pin", (await _browser.SignUpAsync(pin)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.SignUpAsync("481516")).Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task A_part_of_their_own_number_is_refused(int start)
    {
        var number = $"+96393{Random.Shared.Next(10_000_000):D7}";
        await _browser.ProveAsync(number);

        Assert.Equal("obvious-pin", (await _browser.SignUpAsync(number.Substring(4 + start, 6))).Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("48151")]
    [InlineData("4815162")]
    [InlineData("48151a")]
    [InlineData("٤٨١٥١٦")] // the app sends our own digits
    public async Task A_PIN_has_six_digits(string pin)
    {
        await _browser.ProveAsync(Browser.NewNumber());

        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.SignUpAsync(pin)).Status);
        Assert.Equal("choosePin", (await _browser.GetAsync("/sign-in")).Step);
    }

    [Fact]
    public async Task A_wrong_PIN_does_not_sign_in()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var otherPhone = new Browser(server.Http);
        await otherPhone.ProveAsync(number);

        Assert.Equal("wrong-pin", (await otherPhone.SignInAsync("999111")).Problem);
        Assert.False(otherPhone.Cookies.ContainsKey(Browser.SessionCookie));
        Assert.Equal(HttpStatusCode.NoContent, (await otherPhone.SignInAsync()).Status);
    }

    [Fact]
    public async Task After_five_wrong_tries_the_next_must_wait_and_then_longer_each_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var number = await _browser.SignUpWithNewNumberAsync();
        var guesser = new Browser(copy.Http);
        await guesser.ProveAsync(number);

        // Also at the same moment, there are only five.
        var guesses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => guesser.Copy().SignInAsync("999111")));
        Assert.Equal(5, guesses.Count(guess => guess.Problem == "wrong-pin"));
        Assert.Equal(15, guesses.Count(guess => guess.Problem == "too-many-pins"));

        // Even the right one has to wait, or a thief could tell it from the others.
        var early = await guesser.SignInAsync();
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-pins", "900"), (early.Status, early.Problem, early.RetryAfter));

        // A new sign-in, from another browser, gives no new tries.
        foreach (var minutes in (int[])[15, 30, 60, 120, 240, 480, 960, 1440, 1440])
        {
            clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            guesser = new Browser(copy.Http);
            await guesser.ProveAsync(number);
            Assert.Equal("1", (await guesser.SignInAsync()).RetryAfter);

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal("wrong-pin", (await guesser.SignInAsync("999111")).Problem);
        }

        clock.Advance(TimeSpan.FromDays(1));
        guesser = new Browser(copy.Http);
        await guesser.ProveAsync(number);
        Assert.Equal(HttpStatusCode.NoContent, (await guesser.SignInAsync()).Status);

        // The right one gives all five tries back.
        guesser = new Browser(copy.Http);
        await guesser.ProveAsync(number);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("wrong-pin", (await guesser.SignInAsync("999111")).Problem);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await guesser.SignInAsync()).Status);
    }

    /// <summary>
    /// Hashing a PIN keeps a processor busy. Only as many are hashed at once as there are processors, some more wait,
    /// and the rest hears at once that the server is busy.
    /// </summary>
    [Fact]
    public async Task A_crowd_that_types_PINs_does_not_keep_the_server_from_everything_else()
    {
        await using var copy = server.Start();
        var number = await _browser.SignUpWithNewNumberAsync();
        var phone = new Browser(copy.Http);
        await phone.ProveAsync(number);

        // While something else holds the customer's row, nobody gets done with their PIN.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var hold = new NpgsqlCommand($"select 1 from accounts.customers where id = '{await server.IdOfAsync(number)}' for update", connection);
        await hold.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        var crowd = Enumerable.Range(0, Environment.ProcessorCount + 101).Select(_ => phone.Copy().SignInAsync()).ToList();
        var refused = await await Task.WhenAny(crowd).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, 503), (refused.Status, refused.Body.GetProperty("status").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await new Browser(copy.Http).GetAsync("/welcome")).Status);

        await transaction.DisposeAsync();
        var answers = await Task.WhenAll(crowd);
        Assert.Equal(1, answers.Count(answer => answer.Status == HttpStatusCode.ServiceUnavailable));
    }

    [Fact]
    public async Task Nobody_can_make_the_owner_of_a_number_wait_without_the_code()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var stranger = new Browser(server.Http);
        await stranger.AskForCodeAsync(number);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal("wrong-step", (await stranger.SignInAsync("999111")).Problem);
        }

        var owner = new Browser(server.Http);
        await owner.ProveAsync(number);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SignInAsync()).Status);
    }
}
