using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Operations;

namespace Payzo.Server.Tests;

/// <summary>What the limits on codes and PINs count with. Both copies of the server share the counters.</summary>
public sealed class RateLimitsTests(PayzoServer server)
{
    [Fact]
    public async Task What_two_copies_give_back_at_the_same_moment_is_all_back()
    {
        const int most = 1000;
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        await using var otherCopy = server.Start(clock);
        RateLimits[] copies = [.. ((PayzoServer.RunningServer[])[copy, otherCopy]).Select(one => one.Services.GetRequiredService<RateLimits>())];
        var what = $"test/{Guid.NewGuid()}";

        await Task.WhenAll(Enumerable.Range(0, 200).Select(async i =>
        {
            var limits = copies[i % 2];
            await limits.GiveBackAsync(await limits.TakeAsync(what, most, TimeSpan.FromMinutes(1)));
        }));

        Assert.Equal(most - 1, (await copies[0].TakeAsync(what, most, TimeSpan.FromMinutes(1))).Left);
    }
}
