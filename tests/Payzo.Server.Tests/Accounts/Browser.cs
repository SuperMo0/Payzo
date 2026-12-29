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
    public string? Step => Status == HttpStatusCode.OK && Body.TryGetProperty("step", out var step) ? step.GetString() : null;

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

    /// <summary>
    /// What the server gave the app when the person approved something. The app sends it with its next requests. It isn't
    /// part of the cookies, so nobody who copied those has it.
    /// </summary>
    public string? Approval { get; set; }

    /// <summary>Drops the connection of the request that is under way.</summary>
    public CancellationToken HangUp { get; set; }

    /// <summary>A phone number that nobody else has. <see cref="Pin"/> is never a part of it, because the server refuses such a PIN as too easy to guess.</summary>
    public static string NewNumber()
    {
        var number = $"+963944{Interlocked.Increment(ref _numbers) % 1_000_000:D6}";
        return number.Contains(Pin, StringComparison.Ordinal) ? NewNumber() : number;
    }

    /// <summary>A thief's copy of this browser, or the same one a moment earlier.</summary>
    public Browser Copy(HttpClient? server = null) => new(server ?? http) { Cookies = new(Cookies) };

    /// <summary>The same app once more, for requests at the same moment: with everything that it knows.</summary>
    public Browser Same()
    {
        var same = Copy();
        same.Approval = Approval;
        return same;
    }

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

        if (Approval is not null)
        {
            request.Headers.Add("Payzo-Approval", Approval);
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
        if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("approval", out var approval))
        {
            Approval = approval.GetString();
        }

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

    /// <summary>What the app says when somebody taps or types.</summary>
    public Task<Answer> TouchAsync() => PostAsync("/session/activity");

    public Task<Answer> UnlockAsync(string pin = Pin) => PostAsync("/session/unlock", new { pin });

    /// <summary>Unlocks with Face ID or a fingerprint.</summary>
    public async Task<Answer> UnlockAsync(PasskeyMaker passkey) =>
        await PostAsync("/session/unlock", new { passkey = passkey.Use(await AskAsync("/session/unlock/options")) });

    /// <summary>Approves one thing, such as <c>changePin</c>.</summary>
    public Task<Answer> ApproveAsync(string what, string pin = Pin) => PostAsync("/approvals", new Dictionary<string, object> { ["for"] = what, ["pin"] = pin });

    public async Task<Answer> ApproveAsync(string what, PasskeyMaker passkey) =>
        await PostAsync("/approvals", new Dictionary<string, object>
        {
            ["for"] = what,
            ["passkey"] = passkey.Use(await AskAsync("/approvals/options", new Dictionary<string, object> { ["for"] = what })),
        });

    /// <summary>Turns Face ID on, for somebody who has just signed up.</summary>
    public async Task<PasskeyMaker> TurnOnFaceIdAsync(PasskeyMaker? phone = null)
    {
        phone ??= new();
        var added = await PostAsync("/me/passkey", new { passkey = phone.Make(await AskAsync("/me/passkey/options", property: "new")) });
        Assert.Equal(HttpStatusCode.NoContent, added.Status);
        return phone;
    }

    /// <summary>What the browser needs to make or to use a passkey. It has a challenge that works once.</summary>
    public async Task<JsonElement> AskAsync(string address, object? body = null, string property = "options")
    {
        var answer = await PostAsync(address, body);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return answer.Body.GetProperty(property);
    }

    /// <summary>Whether this phone gets anything about the person.</summary>
    public async Task<bool> SeesPersonAsync() => (await GetAsync("/me")).Status == HttpStatusCode.OK;

    /// <summary>What the server says about this phone's session, such as <c>isLocked</c>.</summary>
    public async Task<bool> IsAsync(string what) => (await GetAsync("/session")).Body.GetProperty(what).GetBoolean();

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
        Assert.Equal(HttpStatusCode.OK, (await SignUpAsync()).Status);
        return number;
    }
}
