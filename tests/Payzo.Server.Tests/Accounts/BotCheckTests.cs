using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Altcha;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Security;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Each code costs a sum that takes a phone a second or two. A solution counts once, for ten minutes, and only for the
/// question it belongs to.
/// </summary>
public sealed class BotCheckTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Fact]
    public async Task Without_a_solution_there_is_no_code()
    {
        foreach (var missing in (object[])[new { phone = Browser.NewNumber() }, new { phone = Browser.NewNumber(), botCheck = "" }])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsync("/sign-in/code", missing)).Status);
        }

        var number = Browser.NewNumber();
        foreach (var nonsense in (string[])["nonsense", "bm9uc2Vuc2U=", Encode("null"), Encode("{}"), Encode("""{"challenge":{"parameters":{"data":5}}}""")])
        {
            Assert.Equal("bot-check-failed", (await AskAsync(number, nonsense)).Problem);
        }

        Assert.Empty(Browser.CodesOf(number));
        Assert.Equal(0, PretendTelegram.Shared.QuestionsAbout(number));
    }

    [Fact]
    public async Task A_solution_counts_once_for_all_copies_of_the_server_together()
    {
        await using var other = server.Start();
        var solution = await _browser.SolveBotCheckAsync();

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            AskAsync(Browser.NewNumber(), solution, new Browser(i % 2 == 0 ? server.Http : other.Http))));

        Assert.Single(answers, answer => answer.Step == "code");
        Assert.Equal(19, answers.Count(answer => answer.Problem == "bot-check-failed"));
    }

    [Fact]
    public async Task Another_code_needs_another_solution()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        var number = Browser.NewNumber();
        var solution = await browser.SolveBotCheckAsync();
        Assert.Equal("code", (await AskAsync(number, solution, browser)).Step);
        clock.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal("bot-check-failed", (await browser.PostAsync("/sign-in/new-code", new { botCheck = solution })).Problem);
        Assert.Single(Browser.CodesOf(number));
        // Nothing was sent, so they can ask again at once.
        Assert.True((await browser.AskForNewCodeAsync()).Body.GetProperty("codeWasSent").GetBoolean());
    }

    [Fact]
    public async Task A_solution_is_good_for_ten_minutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await using var copy = server.Start(clock);
        var browser = new Browser(copy.Http);
        var onTime = await browser.SolveBotCheckAsync();
        var tooLate = await browser.SolveBotCheckAsync();

        clock.Advance(TimeSpan.FromSeconds(599));
        Assert.Equal("code", (await AskAsync(Browser.NewNumber(), onTime, browser)).Step);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("bot-check-failed", (await AskAsync(Browser.NewNumber(), tooLate, browser)).Problem);
    }

    [Fact]
    public async Task A_solution_of_a_question_that_is_not_ours_does_not_count()
    {
        var ours = server.Services.GetRequiredService<KeyedHash>();
        var foreign = new KeyedHash(Options.Create(new Keys { Hashing = KeysTests.NewHashingKey() }));

        Assert.Equal("bot-check-failed", (await AskAsync(Browser.NewNumber(), Signed(foreign, "sign-in-code"))).Problem);
        Assert.Equal("bot-check-failed", (await AskAsync(Browser.NewNumber(), Signed(ours, "looking-up-names"))).Problem);
        Assert.Equal("code", (await AskAsync(Browser.NewNumber(), Signed(ours, "sign-in-code"))).Step);
    }

    [Fact]
    public async Task A_changed_question_or_solution_does_not_count()
    {
        Action<JsonNode>[] changes =
        [
            payload => payload["challenge"]!["parameters"]!["cost"] = 2,
            payload => payload["challenge"]!["parameters"]!["nonce"] = new string('0', 32),
            payload => payload["challenge"]!["parameters"]!["keyPrefix"] = "00",
            payload => payload["challenge"]!["parameters"]!["data"]!["until"] = 4_000_000_000,
            payload => payload["challenge"]!["parameters"]!["extra"] = 1,
            payload => payload["challenge"]!["parameters"]!.AsObject().Remove("keySignature"),
            payload => payload["challenge"]!["signature"] = new string('0', 64),
            payload => payload["challenge"]!.AsObject().Remove("signature"),
            payload => payload["solution"]!["derivedKey"] = new string('0', 64),
            payload => payload.AsObject().Remove("solution"),
        ];
        foreach (var change in changes)
        {
            var payload = JsonNode.Parse(Convert.FromBase64String(await _browser.SolveBotCheckAsync()))!;
            change(payload);

            Assert.Equal("bot-check-failed", (await AskAsync(Browser.NewNumber(), Encode(payload.ToJsonString()))).Problem);
        }

        // Read and written again without a change, it does.
        var unchanged = JsonNode.Parse(Convert.FromBase64String(await _browser.SolveBotCheckAsync()))!;
        Assert.Equal("code", (await AskAsync(Browser.NewNumber(), Encode(unchanged.ToJsonString()))).Step);
    }

    /// <summary>The other tests get a sum that takes no time.</summary>
    [Fact]
    public async Task The_real_sum_is_work()
    {
        await using var copy = server.Start(settings: [("SignIn:BotCheck:Tries", "250"), ("SignIn:BotCheck:Rounds", "5000")]);
        var browser = new Browser(copy.Http);
        for (var i = 0; i < 3; i++)
        {
            var solution = await browser.SolveBotCheckAsync();
            var payload = JsonSerializer.Deserialize<JsonElement>(Convert.FromBase64String(solution));

            Assert.Equal(5000, payload.GetProperty("challenge").GetProperty("parameters").GetProperty("cost").GetInt32());
            Assert.InRange(payload.GetProperty("solution").GetProperty("counter").GetInt32(), 125, 375);
            Assert.Equal("code", (await AskAsync(Browser.NewNumber(), solution, browser)).Step);
        }
    }

    private Task<Answer> AskAsync(string number, string solution, Browser? browser = null) =>
        (browser ?? _browser).PostAsync("/sign-in/code", new { phone = number, botCheck = solution });

    /// <summary>A question for some purpose, signed with these keys, and its solution.</summary>
    private static string Signed(KeyedHash hash, string purpose)
    {
        var question = AltchaPow.CreateChallenge(new()
        {
            Algorithm = "PBKDF2/SHA-256",
            Cost = 1,
            Counter = 1,
            Data = new Dictionary<string, object?> { ["for"] = purpose, ["until"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds() },
            HmacSignatureSecret = hash.Of("bot-check", "question"),
            HmacKeySignatureSecret = hash.Of("bot-check", "answer"),
        });
        return Browser.Solve(JsonSerializer.Serialize(question, AltchaJson.SerializerOptions));
    }

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}
