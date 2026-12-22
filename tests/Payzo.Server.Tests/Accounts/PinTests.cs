using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Modules.Accounts.Customers;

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
    /// Whoever hangs up while the PIN is checked can't take a wrong guess back, and a right one signs nobody in.
    /// </summary>
    [Theory(Timeout = 60_000)]
    [InlineData("999111", "2")]
    [InlineData(Browser.Pin, "0")]
    public async Task A_guess_counts_also_when_nobody_waits_for_the_answer(string pin, string wrongPins)
    {
        string lookup;
        await using (var copy = server.Start(settings: server.SecondDatabase))
        {
            var number = await new Browser(copy.Http).SignUpWithNewNumberAsync();
            lookup = copy.Services.GetRequiredService<Phones>().Lookup(new(number));
            var guesser = new Browser(copy.Http);
            await guesser.ProveAsync(number);
            Assert.Equal("wrong-pin", (await guesser.SignInAsync("999111")).Problem);

            // This lets the server look at the customer and check the PIN, but not write down the result yet.
            await using var connection = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(server.OwnerOfEverything) { Database = PayzoServer.Second }.ConnectionString);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await using var hold = new NpgsqlCommand("lock table accounts.customers in share mode", connection);
            await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

            using var hangUp = new CancellationTokenSource();
            guesser.HangUp = hangUp.Token;
            var guess = guesser.SignInAsync(pin);
            while (await AskAsync($"""
                select count(*) from pg_stat_activity
                where datname = '{PayzoServer.Second}' and wait_event_type = 'Lock' and query like 'UPDATE accounts.customers%'
                """) == "0")
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            await hangUp.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => guess);
            await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken); // the server notices
        } // First the lock goes, and then the server, which finishes what it is doing.

        Assert.Equal(wrongPins, await AskAsync($"select wrong_pins from accounts.customers where phone_lookup = '{lookup}'"));
        Assert.Equal("1", await AskAsync(
            $"select count(*) from accounts.sessions s join accounts.customers c on c.id = s.customer_id where phone_lookup = '{lookup}'"));

        Task<string> AskAsync(string sql) => server.AskAsync(sql, PayzoServer.Second);
    }

    /// <summary>
    /// Hashing a PIN keeps a processor busy. Only as many are hashed at once as there are processors, some more wait,
    /// and the rest hears at once that the server is busy.
    /// </summary>
    [Fact]
    public async Task A_crowd_that_types_PINs_does_not_keep_the_server_from_everything_else()
    {
        await using var copy = server.Start();
        const int turns = 9; // each has ten a minute, and signing up was one
        var requests = Environment.ProcessorCount + 101;
        var phones = new List<Browser>();
        var ids = new List<Guid>();
        while (phones.Count * turns < requests)
        {
            var number = await new Browser(server.Http).SignUpWithNewNumberAsync();
            ids.Add(await server.IdOfAsync(number));
            phones.Add(new(copy.Http));
            await phones[^1].ProveAsync(number);
        }

        // While something else holds the customers' rows, nobody gets done with their PIN.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var hold = new NpgsqlCommand("select 1 from accounts.customers where id = any($1) for update", connection);
        hold.Parameters.AddWithValue(ids.ToArray());
        await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var crowd = Enumerable.Range(0, requests).Select(i => phones[i / turns].Copy().SignInAsync()).ToList();
        var refused = await await Task.WhenAny(crowd).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, 503), (refused.Status, refused.Body.GetProperty("status").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await new Browser(copy.Http).GetAsync("/welcome")).Status);

        await transaction.DisposeAsync();
        var answers = await Task.WhenAll(crowd);
        Assert.Equal(1, answers.Count(answer => answer.Status == HttpStatusCode.ServiceUnavailable));
    }

    /// <summary>
    /// A request can take as long as somebody likes to arrive. If it kept a processor meanwhile, a few of them, from people
    /// without an account, would stop everybody else from signing in.
    /// </summary>
    [Fact]
    public async Task Whoever_sends_a_request_slowly_keeps_nobody_from_signing_in()
    {
        await using var copy = server.Start();
        var number = await new Browser(server.Http).SignUpWithNewNumberAsync();
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        SlowBody[] bodies = [.. Enumerable.Range(0, 2 * Environment.ProcessorCount).Select(_ => new SlowBody())];
        Task<Answer>[] slow =
        [
            .. bodies.Select((body, i) => new Browser(copy.Http) { HangUp = enough.Token }.PostAsync(i % 2 == 0 ? "/sign-in" : "/sign-up", body)),
        ];
        await Task.WhenAll(bodies.Select(body => body.IsArriving)).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        var phone = new Browser(copy.Http);
        await phone.ProveAsync(number);
        var signedIn = await phone.SignInAsync().WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, signedIn.Status);
        Assert.All(slow, request => Assert.False(request.IsCompleted));
        await enough.CancelAsync();
        await Task.WhenAny(Task.WhenAll(slow));
    }

    /// <summary>The right PIN gives all tries back, so without another limit, one person could type it all day long.</summary>
    [Fact]
    public async Task One_person_types_ten_PINs_a_minute_from_all_their_phones_together()
    {
        // This clock stands still, so all of this is in one minute.
        await using var copy = server.Start(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var number = await new Browser(copy.Http).SignUpWithNewNumberAsync(); // the first
        Browser[] phones = [new(copy.Http), new(copy.Http)];
        foreach (var phone in phones)
        {
            await phone.ProveAsync(number);
        }

        var answers = await Task.WhenAll(Enumerable.Range(0, 120).Select(i => phones[i % 2].Copy().SignInAsync()));

        Assert.Equal(9, answers.Count(answer => answer.Status == HttpStatusCode.NoContent));
        Assert.All(answers.Where(answer => answer.Status != HttpStatusCode.NoContent), answer =>
        {
            Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-pins"), (answer.Status, answer.Problem));
            Assert.InRange(int.Parse(answer.RetryAfter!, CultureInfo.InvariantCulture), 1, 60);
        });
        await new Browser(copy.Http).SignUpWithNewNumberAsync(); // everybody else has turns of their own
    }

    [Fact]
    public async Task Somebody_new_can_try_ten_PINs_a_minute_too()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var phone = new Browser(copy.Http);
        await phone.ProveAsync(Browser.NewNumber());
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal("obvious-pin", (await phone.SignUpAsync("123456")).Problem);
        }

        Assert.Equal("too-many-pins", (await phone.SignUpAsync()).Problem);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SignUpAsync()).Status);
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

    /// <summary>
    /// A request that says it is large and then arrives bit by bit, fast enough for Kestrel, which hangs up on
    /// whoever sends less than 240 bytes a second.
    /// </summary>
    private sealed class SlowBody : HttpContent
    {
        private readonly TaskCompletionSource _isArriving = new();

        public SlowBody() => Headers.ContentType = new MediaTypeHeaderValue("application/json");

        public Task IsArriving => _isArriving.Task;

        protected override bool TryComputeLength(out long length)
        {
            length = 60_000;
            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var spaces = Encoding.ASCII.GetBytes(new string(' ', 60));
            for (var sent = 0; sent < 60_000; sent += spaces.Length)
            {
                await stream.WriteAsync(spaces, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                if (sent == 600)
                {
                    _isArriving.TrySetResult();
                }

                await Task.Delay(100, cancellationToken);
            }
        }
    }
}
