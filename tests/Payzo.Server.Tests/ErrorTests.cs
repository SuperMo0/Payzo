using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payzo.Server.Tests;

/// <summary>Every error the apps can get back is RFC 9457 problem details.</summary>
public sealed class ErrorTests(PayzoServer server)
{
    [Theory]
    [InlineData("*/*")]
    [InlineData("text/html")] // what a browser asks for when somebody opens the address itself
    public async Task An_address_that_does_not_exist_is_a_problem(string accept)
    {
        using var response = await GetAsync(server.Http, "/api/v1/nothing-here", accept);

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("*/*")]
    [InlineData("text/html")]
    public async Task A_failure_inside_the_server_is_a_problem_that_gives_nothing_away(string accept)
    {
        await using var broken = server.StartWithoutDatabase();

        using var response = await GetAsync(broken.Http, "/api/v1/welcome", accept);

        var problem = await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain("Npgsql", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("payzo_app", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient http, string address, string accept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Add("Accept", accept);
        return await http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.True(Uri.IsWellFormedUriString(problem.GetProperty("type").GetString(), UriKind.Absolute));
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        return problem;
    }
}
