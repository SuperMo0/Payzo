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
}
