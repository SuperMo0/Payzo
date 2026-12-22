using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Whether a number has an account is nobody's business but its owner's. Until somebody proves with a code
/// that the number is theirs, everything has to look the same for both kinds of number.
/// </summary>
public sealed partial class SameAnswerTests(PayzoServer server) : IAsyncLifetime
{
    private string _withAccount = null!;
    private PayzoServer.RunningServer _stoppedClock = null!;
    private readonly string _withoutAccount = Browser.NewNumber();

    public async ValueTask InitializeAsync()
    {
        // No second goes by between two answers, so every wait has to be the same too.
        _stoppedClock = server.Start(new FakeTimeProvider(DateTimeOffset.UtcNow));
        // Just now, and with a wrong code on the way. Nothing of that may count for a stranger who comes after.
        _withAccount = Browser.NewNumber();
        var owner = new Browser(_stoppedClock.Http);
        await owner.AskForCodeAsync(_withAccount);
        var code = Browser.CodesOf(_withAccount)[0];
        await owner.CheckCodeAsync(code == "000000" ? "111111" : "000000");
        Assert.Equal("choosePin", (await owner.CheckCodeAsync(code)).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.SignUpAsync()).Status);
    }

    public ValueTask DisposeAsync() => _stoppedClock.DisposeAsync();

    [Fact]
    public async Task Every_answer_and_every_message_is_the_same()
    {
        var known = await WhatAStrangerSeesAsync(_withAccount);
        var unknown = await WhatAStrangerSeesAsync(_withoutAccount);

        Assert.Equal(unknown.Seen, known.Seen);
        Assert.Contains(known.Seen, seen => seen.Contains("too-many-codes", StringComparison.Ordinal));
        Assert.Contains(known.Seen, seen => seen.Contains("unusable-code", StringComparison.Ordinal));
        Assert.Contains(known.Seen, seen => seen.Contains("too-many-wrong-codes", StringComparison.Ordinal));
        Assert.Contains(known.Seen, seen => seen.Contains("wrong-received-code", StringComparison.Ordinal));
    }

    /// <summary>
    /// The same work takes the same time. The database is asked the same questions for both, and none of them is about
    /// customers, where the difference would be. That is certain where a clock is not.
    /// </summary>
    [Fact]
    public async Task The_server_does_not_even_look_for_an_account()
    {
        var known = await WhatAStrangerSeesAsync(_withAccount);
        var unknown = await WhatAStrangerSeesAsync(_withoutAccount);

        Assert.Equal(unknown.Queries, known.Queries);
        Assert.DoesNotContain(known.Queries, IsAboutSomebody);
        // Each code that was sent is written down, once before and once after.
        Assert.Contains(known.Queries, query => query.Contains("accounts.sent_messages", StringComparison.Ordinal));

        // The same way of looking does see the lookup, once the number is proven.
        var owner = new Browser(server.Http);
        Assert.Contains(await QueriesOfAsync(() => owner.ProveAsync(Browser.NewNumber())), IsAboutSomebody);

        static bool IsAboutSomebody(string query) =>
            query.Contains("customer", StringComparison.OrdinalIgnoreCase) || query.Contains("session", StringComparison.OrdinalIgnoreCase)
            || query.Contains("phone_lookup", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// And measured from outside. A busy computer makes some answers slower and none faster, so the fastest of many
    /// shows how much work there is. What is only noise is gone when it is measured again, and a real difference
    /// stays. The limit is far below the cost of the slow PIN hash.
    /// </summary>
    [Fact]
    public async Task Every_answer_takes_the_same_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(
            clock, ("SignIn:CodesPerHour", "1000"), ("SignIn:CodesPerDay", "1000"), ("SignIn:CodesPerDayInAll", "1000"),
            ("SignIn:WrongCodesPerHour", "1000"), ("SignIn:WrongCodesPerDay", "1000"));
        var measured = new List<string>();
        for (var time = 0; time < 5; time++)
        {
            double known = double.MaxValue, unknown = double.MaxValue;
            for (var round = 0; round < 15; round++)
            {
                known = Math.Min(known, await MillisecondsAsync(copy, _withAccount));
                unknown = Math.Min(unknown, await MillisecondsAsync(copy, _withoutAccount));
            }

            if (Math.Abs(known - unknown) < 10)
            {
                return;
            }

            measured.Add($"with an account {known:F1} ms, without {unknown:F1} ms");
            clock.Advance(TimeSpan.FromHours(1)); // for new codes
        }

        Assert.Fail(string.Join("; ", measured));
    }

    /// <summary>How long a stranger's tries take, up to where only the owner of the number gets further.</summary>
    private static async Task<double> MillisecondsAsync(PayzoServer.RunningServer copy, string number)
    {
        var stranger = new Browser(copy.Http);
        var started = Stopwatch.GetTimestamp();
        Assert.Equal("code", (await stranger.AskForCodeAsync(number)).Step);
        await stranger.CheckCodeAsync("000000");
        await stranger.SignInAsync("999111");
        await stranger.SignUpAsync("999111");
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    /// <summary>Everything somebody can try who types a number that isn't theirs.</summary>
    private async Task<(string[] Seen, string[] Queries)> WhatAStrangerSeesAsync(string number)
    {
        var stranger = new Browser(_stoppedClock.Http);
        var seen = new List<string>();
        var before = Browser.CodesOf(number).Length;
        var queries = await QueriesOfAsync(async () =>
        {
            await See(() => stranger.AskForCodeAsync(number));
            var codes = Browser.CodesOf(number);
            seen.Add($"{codes.Length - before} messages");
            await See(() => stranger.AskForCodeAsync(number));
            await See(() => stranger.AskForNewCodeAsync());
            await See(() => stranger.GetAsync("/sign-in"));
            await See(() => stranger.SignInAsync("999111"));
            await See(() => stranger.SignUpAsync("999111"));
            for (var i = 0; i < 5; i++)
            {
                await See(() => new Browser(_stoppedClock.Http).AskForCodeAsync(number));
            }

            for (var i = 0; i < 6; i++)
            {
                var wrong = (int.Parse(codes[0], CultureInfo.InvariantCulture) + 1) % 1_000_000;
                await See(() => stranger.CheckCodeAsync($"{wrong:D6}"));
            }

            await See(() => stranger.SignOutAsync());
            await See(() => new Browser(_stoppedClock.Http).AskForCodeAsync(number));
            await See(() => new Browser(_stoppedClock.Http).AskForCodeAsync(number, receivedCode: codes.Contains("000000") ? "111111" : "000000"));
        });
        return ([.. seen], queries);

        async Task See(Func<Task<Answer>> request)
        {
            var answer = await request();
            var headers = answer.Headers.Where(header => header.Key != "Date").Select(header => $"{header.Key}: {string.Join(", ", header.Value)}");
            var text = $"{(int)answer.Status} {string.Join(" | ", headers)} {answer.Text}";

            // What differs between any two requests: the number itself, random secrets of a fixed length, and trace ids.
            seen.Add(Changing.Replace(text.Replace(number, "NUMBER", StringComparison.Ordinal), match => new string('.', match.Length)));
        }
    }

    [GeneratedRegex("(?<=payzo-(?:sign-in|device)=)[^;]+|(?<=traceId\":\")[^\"]+")]
    private static partial Regex Changing { get; }

    /// <summary>What the requests that this makes ask the database, in this order.</summary>
    private static async Task<string[]> QueriesOfAsync(Func<Task> requests)
    {
        var queries = new ConcurrentQueue<string>();
        var trace = ActivityTraceId.CreateRandom();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == trace)
                {
                    queries.Enqueue($"{activity.GetTagItem("db.query.text") ?? activity.GetTagItem("db.statement") ?? activity.DisplayName}");
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        // The requests carry the trace of this test to the server, so other tests don't count.
        using var parent = new Activity("test").SetParentId(trace, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded).Start();
        await requests();
        return [.. queries];
    }
}
