using System.Diagnostics;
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

    /// <summary>
    /// A relative address with its full path (RFC 9457, section 3.1.1): the same everywhere, and it can lead to a
    /// page one day.
    /// </summary>
    [Fact]
    public async Task What_the_app_reacts_to_has_an_address_of_our_own()
    {
        using var response = await server.Http.PostAsJsonAsync(
            "/api/v1/sign-in/new-code", new { botCheck = "unread" }, TestContext.Current.CancellationToken);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("/problems/wrong-step", problem.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Of_many_errors_at_the_same_moment_each_is_about_its_own_request()
    {
        var errors = await Task.WhenAll(Enumerable.Range(0, 3000).Select(_ => TraceOfAnErrorAsync()));

        Assert.All(errors, error => Assert.Equal(error.Sent, error.Answered));
    }

    [Fact]
    public async Task Nobody_can_fill_the_servers_memory_with_a_huge_request()
    {
        using var response = await server.Http.PostAsJsonAsync(
            "/api/v1/sign-in/code", new { phone = new string('0', 100_000) }, TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task A_field_that_the_API_does_not_know_is_refused()
    {
        using var response = await server.Http.PostAsJsonAsync(
            "/api/v1/sign-in/code", new { phone = "0944123456", botCheck = "unread", isAdmin = true }, TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    /// <summary>Which request got an error, and which one the error says it is about.</summary>
    private async Task<(string Sent, string Answered)> TraceOfAnErrorAsync()
    {
        var trace = ActivityTraceId.CreateRandom().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sign-in/new-code") { Content = JsonContent.Create(new { botCheck = "unread" }) };
        request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        using var response = await server.Http.SendAsync(request, TestContext.Current.CancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (trace, problem.GetProperty("traceId").GetString()!.Split('-')[1]);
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
