using System.Net;

namespace Payzo.Server.Tests;

/// <summary>
/// "Alive" is what the load balancer asks all the time, and "ready" is what the local stack and a release
/// wait for.
/// </summary>
public sealed class HealthTests(PayzoServer server)
{
    [Fact]
    public async Task The_server_is_ready_when_its_database_and_Redis_answer()
    {
        Assert.Equal(HttpStatusCode.Accepted, await StatusAsync(server.Http,   "/health/ready"));
    }

    [Fact]
    public async Task Without_its_database_the_server_is_alive_but_not_ready()
    {
        await using var broken = server.StartWithoutDatabase();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(broken.Http, "/health/live"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync(broken.Http, "/health/ready"));
    }

    [Fact]
    public async Task Without_Redis_the_server_is_alive_but_not_ready()
    {
        await using var broken = server.StartWithoutRedis();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(broken.Http, "/health/live"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await StatusAsync(broken.Http, "/health/ready"));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient http, string address)
    {
        using var response = await http.GetAsync(address, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
