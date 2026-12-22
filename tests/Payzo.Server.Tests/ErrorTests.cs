using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payzo.Server.Tests;

/// <summary>Every error the apps can get back is RFC 9457 problem details.</summary>
public sealed class ErrorTests(PayzoServer server)
{
    [Fact]
    public async Task An_address_that_does_not_exist_is_a_problem()
    {
        using var response = await server.Http.GetAsync("/api/v1/nothing-here", TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_failure_inside_the_server_is_a_problem_that_gives_nothing_away()
    {
        await using var broken = server.StartWithoutDatabase();

        using var response = await broken.Http.GetAsync("/api/v1/welcome", TestContext.Current.CancellationToken);

        var problem = await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain("Npgsql", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("payzo_app", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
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
