using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Payzo.Server.Operations;

/// <summary>
/// <c>/health/live</c> says this copy of the server runs; the load balancer sends people only to copies
/// that do. <c>/health/ready</c> says it can also reach PostgreSQL and Redis; whoever starts the system
/// waits for that. The load balancer doesn't ask it, because every copy shares the same PostgreSQL and
/// Redis: without Redis, it would then turn everybody away, including people who don't need Redis.
/// Neither is reachable from outside, where only <c>/api</c> is passed on.
/// </summary>
internal static class Health
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static void AddHealth(this IHostApplicationBuilder builder) =>
        builder.Services.AddHealthChecks()
            .AddNpgSql(
                services => services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Payzo,
                name: "postgres",
                timeout: Timeout)
            .AddCheck<RedisCheck>("redis", timeout: Timeout);

    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
    }

    // AspNetCore.HealthChecks.Redis ignores the timeout: without Redis it takes 6 seconds to say so.
    private sealed class RedisCheck(IConnectionMultiplexer redis) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            await redis.GetDatabase().PingAsync().WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
    }
}
