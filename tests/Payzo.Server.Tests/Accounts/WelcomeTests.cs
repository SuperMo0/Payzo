using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payzo.Server.Tests.Accounts;

public sealed class WelcomeTests(PayzoServer server)
{
    [Fact]
    public async Task The_welcome_message_is_in_Arabic()
    {
        using var response = await server.Http.GetAsync("/api/v1/welcome", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("أهلاً بك في بايزو", body.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("en", "Welcome to Payzo")]
    [InlineData("en-GB,en;q=0.9,ar;q=0.8", "Welcome to Payzo")]
    [InlineData("ar", "أهلاً بك في بايزو")]
    [InlineData("de, en;q=0.1, ar-SY;q=0.5", "أهلاً بك في بايزو")]
    [InlineData("de", "أهلاً بك في بايزو")]
    [InlineData("en;q=0", "أهلاً بك في بايزو")]
    [InlineData("fr, de, tr, ku, en", "Welcome to Payzo")]
    [InlineData("not a language;;", "أهلاً بك في بايزو")]
    public async Task The_welcome_message_follows_the_language_the_app_asks_for(string languages, string expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/welcome");
        request.Headers.TryAddWithoutValidation("Accept-Language", languages);

        using var response = await server.Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Accept-Language", response.Headers.Vary);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(expected, body.GetProperty("message").GetString());
    }
}
