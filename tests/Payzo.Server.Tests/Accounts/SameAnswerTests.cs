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
    private readonly string _withoutAccount = Browser.NewNumber();

    public async ValueTask InitializeAsync()
    {
        // Signed up long ago, so the code for that doesn't count towards the limit any more.
        await using var copy = server.Start(new FakeTimeProvider(DateTimeOffset.UtcNow - TimeSpan.FromHours(2)));
        _withAccount = await new Browser(copy.Http).SignUpWithNewNumberAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Every_answer_and_every_message_is_the_same()
    {
        var known = await WhatAStrangerSeesAsync(_withAccount);
        var unknown = await WhatAStrangerSeesAsync(_withoutAccount);

        Assert.Equal(unknown.Seen, known.Seen);
        Assert.Contains(known.Seen, seen => seen.Contains("too-many-codes", StringComparison.Ordinal));
        Assert.Contains(known.Seen, seen => seen.Contains("unusable-code", StringComparison.Ordinal));
    }

    /// <summary>
    /// The same work takes the same time. Nothing here asks the database anything, where the difference would be,
    /// and that is certain where a clock is not.
    /// </summary>
    [Fact]
    public async Task The_server_does_not_even_look_for_an_account()
    {
        var known = await WhatAStrangerSeesAsync(_withAccount);
        var unknown = await WhatAStrangerSeesAsync(_withoutAccount);

        Assert.Equal((0, 0), (known.Queries, unknown.Queries));

        // The same way of counting does see the lookup, once the number is proven.
        var owner = new Browser(server.Http);
        Assert.NotEqual(0, await QueriesOfAsync(() => owner.ProveAsync(Browser.NewNumber())));
    }

    /// <summary>
    /// And measured from outside. The two kinds take turns, so a busy computer slows both down. The limit is far
    /// below the cost of the slow PIN hash, and above the noise of the clock.
    /// </summary>
    [Fact]
    public async Task Every_answer_takes_the_same_time()
    {
        await using var copy = server.Start(settings: ("SignIn:CodesPerHour", "20"));
        const int rounds = 15;
        List<double> known = [], unknown = [];
        for (var round = 0; round < rounds; round++)
        {
            foreach (var (number, times) in round % 2 == 0
                ? ((string, List<double>)[])[(_withAccount, known), (_withoutAccount, unknown)]
                : [(_withoutAccount, unknown), (_withAccount, known)])
            {
                var stranger = new Browser(copy.Http);
                var started = Stopwatch.GetTimestamp();
                Assert.Equal("code", (await stranger.AskForCodeAsync(number)).Step);
                await stranger.CheckCodeAsync("000000");
                await stranger.SignInAsync("999111");
                await stranger.SignUpAsync("999111");
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }

        Assert.True(
            Math.Abs(Median(known) - Median(unknown)) < 10,
            $"With an account {Median(known):F1} ms, without {Median(unknown):F1} ms.");
    }

    /// <summary>Everything somebody can try who types a number that isn't theirs.</summary>
    private async Task<(string[] Seen, int Queries)> WhatAStrangerSeesAsync(string number)
    {
        var stranger = new Browser(server.Http);
        var seen = new List<string>();
        var before = (await stranger.CodesOfAsync(number)).Length;
        var queries = await QueriesOfAsync(async () =>
        {
            await See(() => stranger.AskForCodeAsync(number));
            var codes = await stranger.CodesOfAsync(number);
            seen.Add($"{codes.Length - before} messages");
            await See(() => stranger.AskForCodeAsync(number));
            await See(() => stranger.PostAsync("/sign-in/new-code"));
            await See(() => stranger.GetAsync("/sign-in"));
            await See(() => stranger.SignInAsync("999111"));
            await See(() => stranger.SignUpAsync("999111"));
            for (var i = 0; i < 6; i++)
            {
                var wrong = (int.Parse(codes[0], CultureInfo.InvariantCulture) + 1) % 1_000_000;
                await See(() => stranger.CheckCodeAsync($"{wrong:D6}"));
            }

            await See(() => stranger.PostAsync("/session"));
            for (var i = 0; i < 5; i++)
            {
                await See(() => new Browser(server.Http).AskForCodeAsync(number));
            }
        });
        return ([.. seen], queries);

        async Task See(Func<Task<Answer>> request)
        {
            var answer = await request();
            var headers = answer.Headers.Where(header => header.Key != "Date").Select(header => $"{header.Key}: {string.Join(", ", header.Value)}");
            var text = $"{(int)answer.Status} {string.Join(" | ", headers)} {answer.Text}";

            // What differs between any two requests: the number itself, random secrets of a fixed length, trace ids,
            // and the seconds that went by.
            seen.Add(Changing.Replace(text.Replace(number, "NUMBER", StringComparison.Ordinal), match => new string('.', match.Length)));
        }
    }

    [GeneratedRegex("(?<=payzo-sign-in=)[^;]+|(?<=traceId\":\")[^\"]+|(?<=InSeconds\":)[0-9]+|(?<=Retry-After: )[0-9]+")]
    private static partial Regex Changing { get; }

    /// <summary>How many questions the database got from the requests that this makes.</summary>
    private static async Task<int> QueriesOfAsync(Func<Task> requests)
    {
        var queries = 0;
        var trace = ActivityTraceId.CreateRandom();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = activity =>
            {
                if (activity.TraceId == trace)
                {
                    Interlocked.Increment(ref queries);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        // The requests carry the trace of this test to the server, so other tests don't count.
        using var parent = new Activity("test").SetParentId(trace, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded).Start();
        await requests();
        return queries;
    }

    private static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);
}
