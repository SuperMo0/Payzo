using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payzo.Server.Tests.Accounts;

/// <summary>What the server answered.</summary>
public sealed record Answer(HttpStatusCode Status, JsonElement Body, HttpHeaders Headers, string Text)
{
    /// <summary>The step a sign-in is at.</summary>
    public string? Step => Status == HttpStatusCode.OK ? Body.GetProperty("step").GetString() : null;

    /// <summary>How many seconds to wait before the next try counts.</summary>
    public string? RetryAfter => Headers.TryGetValues("Retry-After", out var values) ? values.Single() : null;

    /// <summary>What went wrong, without the part that is the same for every problem of Payzo.</summary>
    public string? Problem => (int)Status >= 400 ? Body.GetProperty("type").GetString()!.Replace("urn:payzo:problem:", "", StringComparison.Ordinal) : null;
}

/// <summary>
/// One person's browser. It keeps their cookies and access token, and calls the API the way the app does.
/// .NET's own cookies don't do, because they never send a secure cookie over plain HTTP.
/// </summary>
public sealed class Browser(HttpClient http)
{
    public const string Pin = "481516";
    public const string SignInCookie = "__Host-payzo-sign-in";
    public const string SessionCookie = "__Host-payzo-session";

    private static int _numbers = Random.Shared.Next(1_000_000);

    public Dictionary<string, string> Cookies { get; private init; } = [];

    public string? AccessToken { get; set; }

    /// <summary>Headers for every request, such as the ones a real browser adds.</summary>
    public Dictionary<string, string> Headers { get; } = [];

    /// <summary>A phone number that nobody else has.</summary>
    public static string NewNumber() => $"+963944{Interlocked.Increment(ref _numbers) % 1_000_000:D6}";

    /// <summary>A thief's copy of this browser, or the same one a moment earlier.</summary>
    public Browser Copy() => new(http) { Cookies = new(Cookies), AccessToken = AccessToken };

    public Task<Answer> GetAsync(string address) => SendAsync(HttpMethod.Get, address);

    public Task<Answer> PostAsync(string address, object? body = null) => SendAsync(HttpMethod.Post, address, body);

    public async Task<Answer> SendAsync(HttpMethod method, string address, object? body = null)
    {
        using var request = new HttpRequestMessage(method, $"/api/v1{address}");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (Cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(cookie => $"{cookie.Key}={cookie.Value}")));
        }

        if (AccessToken is not null)
        {
            request.Headers.Authorization = new("Bearer", AccessToken);
        }

        foreach (var (name, value) in Headers)
        {
            request.Headers.Add(name, value);
        }

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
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

    public Task<Answer> AskForCodeAsync(string number) => PostAsync("/sign-in/code", new { phone = number });

    public Task<Answer> CheckCodeAsync(string code) => PostAsync("/sign-in/code/check", new { code });

    public async Task<Answer> SignInAsync(string pin = Pin) => Keep(await PostAsync("/sign-in", new { pin }));

    public async Task<Answer> SignUpAsync(string pin = Pin, bool isAdult = true) =>
        Keep(await PostAsync("/sign-up", new { isAdult, pin }));

    public async Task<Answer> RenewAsync()
    {
        var answer = await PostAsync("/session");
        if (answer.Status == HttpStatusCode.OK && answer.Body.GetProperty("session") is { ValueKind: JsonValueKind.Object } session)
        {
            AccessToken = session.GetProperty("accessToken").GetString();
        }

        return answer;
    }

    /// <summary>The codes that this number got, the newest first.</summary>
    public async Task<string[]> CodesOfAsync(string number)
    {
        var inbox = await GetAsync("/developer/inbox");
        return [.. from message in inbox.Body.EnumerateArray()
                   where message.GetProperty("phone").GetString() == number
                   select message.GetProperty("code").GetString()];
    }

    /// <summary>Types the number and the code that arrives.</summary>
    public async Task<Answer> ProveAsync(string number)
    {
        Assert.Equal("code", (await AskForCodeAsync(number)).Step);
        return await CheckCodeAsync((await CodesOfAsync(number))[0]);
    }

    /// <summary>Signs a new person up.</summary>
    public async Task<string> SignUpWithNewNumberAsync()
    {
        var number = NewNumber();
        Assert.Equal("choosePin", (await ProveAsync(number)).Step);
        Assert.Equal(HttpStatusCode.OK, (await SignUpAsync()).Status);
        return number;
    }

    private Answer Keep(Answer answer)
    {
        if (answer.Status == HttpStatusCode.OK)
        {
            AccessToken = answer.Body.GetProperty("accessToken").GetString();
        }

        return answer;
    }
}
