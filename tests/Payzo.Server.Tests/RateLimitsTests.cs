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

    [Fact]
    public async Task Money_that_two_copies_give_back_at_the_same_moment_is_all_back()
    {
        const int most = 1_000_000;
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        await using var otherCopy = server.Start(clock);
        RateLimits[] copies = [.. ((PayzoServer.RunningServer[])[copy, otherCopy]).Select(one => one.Services.GetRequiredService<RateLimits>())];
        var quota = new Quota($"test/{Guid.NewGuid()}", most, TimeSpan.FromMinutes(1), Amount: 700);

        await Task.WhenAll(Enumerable.Range(0, 200).Select(async i =>
        {
            var limits = copies[i % 2];
            await limits.GiveBackAsync((await limits.TakeAsync(quota)).Counter, 650); // it cost less than was kept free
        }));

        Assert.Equal(most - (200 * 50), (await copies[0].LookAsync(quota))[0].Left);
    }

    /// <summary>All of a request's limits count it, or none does, also when some have no room.</summary>
    [Fact]
    public async Task Of_several_limits_all_count_or_none_does()
    {
        var limits = server.Services.GetRequiredService<RateLimits>();
        var (wide, narrow) = (new Quota($"test/{Guid.NewGuid()}", 100, TimeSpan.FromDays(1)), new Quota($"test/{Guid.NewGuid()}", 7, TimeSpan.FromHours(1)));

        var taken = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => limits.TakeAllAsync(wide, narrow)));

        Assert.Equal(7, taken.Count(limit => limit.All(one => one.IsAllowed)));
        // Whoever was refused heard of the limit that had no room.
        Assert.All(taken.Where(limit => limit.Length == 1), limit => Assert.StartsWith($"rate-limit:{narrow.What}:", limit[0].Counter, StringComparison.Ordinal));
        Assert.Equal([93, 0], (await limits.LookAsync(wide, narrow)).Select(limit => limit.Left));
    }
}
