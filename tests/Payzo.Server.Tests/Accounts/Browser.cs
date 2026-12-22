using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Altcha;

namespace Payzo.Server.Tests.Accounts;

/// <summary>What the server answered.</summary>
public sealed record Answer(HttpStatusCode Status, JsonElement Body, HttpHeaders Headers, string Text)
{
    /// <summary>The step a sign-in is at.</summary>
    public string? Step => Status == HttpStatusCode.OK ? Body.GetProperty("step").GetString() : null;

    /// <summary>How many seconds to wait before the next try counts.</summary>
    public string? RetryAfter => Headers.TryGetValues("Retry-After", out var values) ? values.Single() : null;

    /// <summary>What went wrong, without the part that is the same for every problem of Payzo.</summary>
    public string? Problem => (int)Status >= 400 ? Body.GetProperty("type").GetString()!.Replace("/problems/", "", StringComparison.Ordinal) : null;
}

/// <summary>
/// One person's browser. It keeps their cookies, and calls the API the way the app does.
/// .NET's own cookies don't do, because they never send a secure cookie over plain HTTP.
/// </summary>
public sealed class Browser(HttpClient http)
{
    public const string Pin = "481516";
    public const string SignInCookie = "__Host-Http-payzo-sign-in";
    public const string SessionCookie = "__Host-Http-payzo-session";
    public const string DeviceCookie = "__Host-Http-payzo-device";

    private static int _numbers = Random.Shared.Next(1_000_000);

    public Dictionary<string, string> Cookies { get; private init; } = [];

    /// <summary>Headers for every request, such as the ones a real browser adds.</summary>
    public Dictionary<string, string> Headers { get; } = [];

    /// <summary>Drops the connection of the request that is under way.</summary>
    public CancellationToken HangUp { get; set; }

    /// <summary>A phone number that nobody else has.</summary>
    public static string NewNumber() => $"+963944{Interlocked.Increment(ref _numbers) % 1_000_000:D6}";

    /// <summary>A thief's copy of this browser, or the same one a moment earlier.</summary>
    public Browser Copy(HttpClient? server = null) => new(server ?? http) { Cookies = new(Cookies) };

    public Task<Answer> GetAsync(string address) => SendAsync(HttpMethod.Get, address);

    public Task<Answer> PostAsync(string address, object? body = null) => SendAsync(HttpMethod.Post, address, body);

    public async Task<Answer> SendAsync(HttpMethod method, string address, object? body = null)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken, HangUp);
        using var request = new HttpRequestMessage(method, $"/api/v1{address}");
        request.Content = body switch
        {
            null => null,
            HttpContent content => content,
            _ => JsonContent.Create(body),
        };

        if (Cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
        }

        foreach (var (name, value) in Headers)
        {
            request.Headers.Add(name, value);
        }

        using var response = await http.SendAsync(request, ends.Token);
        foreach (var cookie in response.Headers.TryGetValues("Set-Cookie", out var all) ? all : [])
        {
            var (name, value) = cookie.Split(';')[0].Split('=', 2) is [var left, var right] ? (left, right) : default;
            Cookies[name] = value;
            if (value.Length == 0)
            {
                Cookies.Remove(name);
            }
        }

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var json = text.Length > 0 ? JsonElement.Parse(text) : default;
        return new(response.StatusCode, json, response.Headers, text);
    }

    /// <param name="number">The number that should get the code.</param>
    /// <param name="receivedCode">A code that this number got before, for somebody who met its limit.</param>
    public async Task<Answer> AskForCodeAsync(string number, string? receivedCode = null) =>
        await PostAsync("/sign-in/code", new { phone = number, botCheck = await SolveBotCheckAsync(), receivedCode });

    public async Task<Answer> AskForNewCodeAsync(string? receivedCode = null) =>
        await PostAsync("/sign-in/new-code", new { botCheck = await SolveBotCheckAsync(), receivedCode });

    /// <summary>Solves the sum that the app solves while somebody types.</summary>
    public async Task<string> SolveBotCheckAsync() => Solve((await GetAsync("/sign-in/bot-check")).Text);

    public static string Solve(string question)
    {
        var challenge = JsonSerializer.Deserialize<Challenge>(question, AltchaJson.SerializerOptions)!;
        var solution = AltchaPow.SolveChallenge(new() { Challenge = challenge }, TestContext.Current.CancellationToken);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new Payload { Challenge = challenge, Solution = solution }, AltchaJson.SerializerOptions)));
    }

    public Task<Answer> CheckCodeAsync(string code) => PostAsync("/sign-in/code/check", new { code });

    public Task<Answer> SignInAsync(string pin = Pin) => PostAsync("/sign-in", new { pin });

    public Task<Answer> SignUpAsync(string pin = Pin, bool isAdult = true) => PostAsync("/sign-up", new { isAdult, pin });

    public Task<Answer> SignOutAsync() => SendAsync(HttpMethod.Delete, "/session");

    /// <summary>The codes that this number got in Telegram, the newest first.</summary>
    public static string[] CodesOf(string number) => [.. PretendTelegram.Shared.MessagesOf(number).Select(message => message.Code)];

    /// <summary>Types the number and the code that arrives.</summary>
    public async Task<Answer> ProveAsync(string number)
    {
        Assert.Equal("code", (await AskForCodeAsync(number)).Step);
        return await CheckCodeAsync(CodesOf(number)[0]);
    }

    /// <summary>Signs a new person up.</summary>
    public async Task<string> SignUpWithNewNumberAsync()
    {
        var number = NewNumber();
        Assert.Equal("choosePin", (await ProveAsync(number)).Step);
        Assert.Equal(HttpStatusCode.NoContent, (await SignUpAsync()).Status);
        return number;
    }
}
