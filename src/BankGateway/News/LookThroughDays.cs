using BankGateway.CoreSystem;
using BankGateway.Database;
using BankGateway.Messages;
using BankGateway.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace BankGateway.News;

/// <summary>
/// Finds what a bank has booked for a payment after the gateway has stopped looking at it, above all money that comes back days later. It reads the
/// bank's list of each day since the last look, and lets <see cref="PaymentNews"/> look again at each payment of which nobody has told everything.
/// </summary>
/// <remarks>What was booked before the gateway began with this is no news, so the first look after an update tells nobody anything.</remarks>
[DisallowConcurrentExecution]
internal sealed partial class LookThroughDays(
    GatewayDbContext database, IServiceProvider services, IOptions<GatewaySettings> settings, TimeProvider time, ILogger<LookThroughDays> logger) : IJob
{
    /// <summary>How often it asks whether it is time again. All copies of the gateway share the looks at a bank.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(5);

    /// <summary>For each list.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (settings.Value.PartnersToTell is not [_, ..] partners)
        {
            return;
        }

        foreach (var bank in settings.Value.Banks.Select(bank => bank.Id))
        {
            try
            {
                await LookAsync(bank, partners, cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                CannotLook(bank, error); // the next look begins where the last good one was
            }
        }
    }

    private async Task LookAsync(string bank, string[] partners, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await database.Database.ExecuteSqlAsync(
            $"insert into gateway.day_looks (bank, began, looked_at, next_at) values ({bank}, {now}, {now}, {now}) on conflict do nothing", cancellationToken);
        var mine = await database.DayLooks.FromSql($"update gateway.day_looks set next_at = {now + LookEvery} where bank = {bank} and next_at <= {now} returning *")
            .AsNoTracking().ToListAsync(cancellationToken);
        if (mine is not [var look])
        {
            return;
        }

        var core = services.GetRequiredKeyedService<ICoreSystem>(bank);
        // Each bank has a calendar of its own, whose days can begin up to 14 hours before or after ours.
        var from = look.LookedAt > now - NewsItem.CountsFor ? look.LookedAt : now - NewsItem.CountsFor;
        var (day, last) = (DateOnly.FromDateTime(from.UtcDateTime).AddDays(-1), DateOnly.FromDateTime(now.UtcDateTime).AddDays(1));
        for (; day <= last; day = day.AddDays(1))
        {
            using var enough = new CancellationTokenSource(Patience, time);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(enough.Token, cancellationToken);
            var news =
                from booking in await core.ListDayAsync(day, stop.Token)
                where partners.Contains(booking.Partner)
                from topic in TopicsOf(bank, booking, since: look.Began)
                select (booking.Partner, booking.Reference, topic);
            await LookAgainAsync([.. news], now, stop.Token);
        }

        await database.DayLooks.Where(one => one.Bank == bank && one.LookedAt < now).ExecuteUpdateAsync(one => one.SetProperty(it => it.LookedAt, now), cancellationToken);
    }

    /// <summary>What a partner should have heard about it by now.</summary>
    private static IEnumerable<string> TopicsOf(string bank, Booking booking, DateTimeOffset since)
    {
        foreach (var line in AccountLine.Of(bank, booking).Where(line => line.BookedAt >= since))
        {
            yield return NewsItem.TopicOf(bank, line.Reference);
        }

        // The payer's bank can learn this hours later, and it adds no line.
        if (booking.HasArrived && booking.FromBank == bank && booking.BookedAt >= since)
        {
            yield return NewsItem.Ending;
        }
    }

    /// <summary>For those that the gateway is looking at already, there is nothing to do.</summary>
    private Task<int> LookAgainAsync((string Partner, string Reference, string Topic)[] news, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string[] partners = [.. news.Select(one => one.Partner)], references = [.. news.Select(one => one.Reference)], topics = [.. news.Select(one => one.Topic)];
        return news is [] ? Task.FromResult(0) : database.Database.ExecuteSqlAsync(
            $"""
            update gateway.payment_orders one set look_at = {now}
            where look_at is null and (partner, reference) in (
              select fresh.partner, fresh.reference from unnest({partners}, {references}, {topics}) as fresh (partner, reference, topic)
              where not exists (select from gateway.news known where (known.partner, known.reference, known.topic) = (fresh.partner, fresh.reference, fresh.topic)))
            """, cancellationToken);
    }

    [LoggerMessage(LogLevel.Error, "The gateway couldn't look through the days of {Bank}. Partners hear later of what was booked there, such as money that came back.")]
    private partial void CannotLook(string bank, Exception error);
}
