using System.Collections.Concurrent;
using BankGateway.CoreSystem;
using BankGateway.Database;
using BankGateway.Messages;
using BankGateway.Settings;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BankGateway.News;

/// <summary>
/// Looks what has happened to the payments that partners have ordered, and writes down what they should hear about it: one message for each line
/// that a bank here has booked, and one for how the payment has ended.
/// </summary>
/// <remarks>
/// <para>
/// None of this is in the way of an order: it runs beside the requests, and asks the core system what a partner could ask too. So a message never
/// says more than an answer, and a slow order is found as soon as it is booked, although nobody waits for the call any more.
/// </para>
/// <para>
/// The message is written down in the same transaction that stops the looking. If the program stops anywhere before that, the next look finds the
/// same again.
/// </para>
/// </remarks>
internal sealed partial class PaymentNews(
    IServiceScopeFactory scopes, NewsSender sender, IDataProtectionProvider protection, IOptions<GatewaySettings> settings, TimeProvider time, ILogger<PaymentNews> logger)
{
    /// <summary>How many one copy of the gateway takes at a time. It looks at all of them together, so that one without an answer holds up no other.</summary>
    private const int MostAtOnce = 20;

    /// <summary>How many questions one copy asks the system of a bank at the same moment. If that hangs, people's own orders wait there too.</summary>
    private const int MostQuestions = 10;

    /// <summary>How long a core system has to answer when nobody waits for it.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>
    /// So long another copy leaves a payment alone. If this one stops in the middle, or waits longer for a bank, the payment comes again then. Two that look
    /// at the same one write each message down once.
    /// </summary>
    private static readonly TimeSpan Reserved = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ShortestWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>
    /// If a bank says for so long only that the money has left, it probably won't ever say more. What comes after that is found by
    /// <see cref="LookThroughDays"/>.
    /// </summary>
    private static readonly TimeSpan LooksFor = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _questions = new();

    /// <summary>Looks at those payments whose time has come.</summary>
    public async Task LookAsync(string[] partners, CancellationToken cancellationToken)
    {
        while (await TakeAsync(partners, cancellationToken) is [_, ..] due)
        {
            await Task.WhenAll(due.Select(order => LookAtAsync(order, cancellationToken)));
            if (due.Count < MostAtOnce)
            {
                return;
            }
        }
    }

    private async Task<List<PaymentOrder>> TakeAsync(string[] partners, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GatewayDbContext>().PaymentOrders.FromSql(
            $"""
            with due as materialized (
              select partner, reference from gateway.payment_orders
              where look_at <= {now} and partner = any({partners}) order by look_at limit {MostAtOnce} for update skip locked)
            update gateway.payment_orders one set look_at = {now + Reserved}
            from due where one.partner = due.partner and one.reference = due.reference
            returning one.*
            """).AsNoTracking().ToListAsync(cancellationToken);
    }

    private async Task LookAtAsync(PaymentOrder order, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<GatewayDbContext>();
        try
        {
            if (!await NoteAsync(order, database, cancellationToken))
            {
                return;
            }
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            // It may go wrong in the same way each time, so this one waits longer and longer too.
            CannotLook(order.Partner, order.Reference, error);
            await LookAgainAsync(database, order, NextLook(order, hasLeft: true, isOver: false), cancellationToken);
            return;
        }

        await sender.SendDueAsync(settings.Value.FindPartner(order.Partner), alsoAgain: false, cancellationToken); // at once, because somebody may be watching
    }

    /// <returns>Whether there is something new.</returns>
    private async Task<bool> NoteAsync(PaymentOrder order, GatewayDbContext database, CancellationToken cancellationToken)
    {
        var payment = order.Open(protection);
        // One of the two can be at a bank with a gateway of its own. That one never saw the order, so nobody hears yet what is booked there (#59).
        string[] banks = [.. ((string[])[payment.FromBank, payment.ToBank]).Distinct().Where(bank => settings.Value.Banks.Any(one => one.Id == bank))];
        var asked = await Task.WhenAll(banks.Select(async bank => (Bank: bank, Standing: await AskAsync(order.Partner, payment, bank, cancellationToken))));

        var (now, news) = (time.GetUtcNow(), new List<(string Topic, string Kind, Func<string> Write)>());
        var (status, showsArrival) = ((string?)null, !banks.Contains(payment.ToBank));
        foreach (var (bank, standing) in asked)
        {
            foreach (var line in standing?.Booking is { } booking ? AccountLine.Of(bank, booking) : [])
            {
                showsArrival |= !line.IsPayers;
                news.Add((NewsItem.TopicOf(bank, line.Reference), IsoMessages.MoneyMoved, () => PaymentMessages.WriteMoved(bank, payment, line, now)));
            }

            status ??= standing?.Status; // only the payer's bank says one
            if (standing?.Status is "ACCC" or "RJCT") // these two never change any more
            {
                news.Add((NewsItem.Ending, IsoMessages.PaymentStatus, () => PaymentMessages.WriteStatus(payment, standing.Status, standing.Reason, now)));
            }
        }

        var known = await database.News.Where(one => one.Partner == order.Partner && one.Reference == order.Reference).Select(one => one.Topic).ToListAsync(cancellationToken);
        var fresh = news.Where(one => !known.Contains(one.Topic)).ToList();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        foreach (var (topic, kind, write) in fresh)
        {
            var id = Guid.CreateVersion7(now);
            // Another copy can have noted the same meanwhile. Whichever is first counts.
            await database.Database.ExecuteSqlAsync(
                $"""
                insert into gateway.news (id, partner, reference, topic, kind, text, noted_at, tries, try_at)
                values ({id}, {order.Partner}, {order.Reference}, {topic}, {kind}, {NewsItem.Protect(protection, order.Partner, id, write())}, {now}, 0, {now})
                on conflict do nothing
                """,
                cancellationToken);
        }

        // If the recipient's bank is here too, its own line belongs to "it has arrived". The money can be booked right between the two answers.
        var hasEnded = status == "RJCT" || (status == "ACCC" && showsArrival);
        var hasLeft = status is "ACSC" or "ACCC";
        var isOver = asked.All(one => one.Standing is not null) && (hasEnded || (hasLeft && now - order.ReceivedAt >= LooksFor));
        await LookAgainAsync(database, order, NextLook(order, hasLeft, isOver), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return fresh is not [];
    }

    /// <returns>What this bank says to a partner that asks now. Null if there is no answer.</returns>
    private async Task<PaymentStanding?> AskAsync(string partner, PaymentInstruction payment, string bank, CancellationToken cancellationToken)
    {
        var questions = _questions.GetOrAdd(bank, _ => new(MostQuestions));
        await questions.WaitAsync(cancellationToken);
        try
        {
            using var enough = new CancellationTokenSource(Patience, time);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(enough.Token, cancellationToken);
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<PaymentOrders>().FindAsync(
                partner, new(bank, payment.EndToEndId, payment.Uetr), other => scope.ServiceProvider.GetRequiredKeyedService<ICoreSystem>(other), stop.Token);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            NoAnswer(bank, payment.Uetr, partner, error.GetType().Name);
            return null;
        }
        finally
        {
            questions.Release();
        }
    }

    /// <summary>
    /// Every second at first, because the person who has paid is watching, and then less and less often: as long as the order waits in the bank, never
    /// sooner than after a sixtieth of the time that it has taken so far.
    /// </summary>
    /// <param name="hasLeft">The money has left, and the bank doesn't know more. Often it never will, so a tenth of the time is soon enough.</param>
    private DateTimeOffset? NextLook(PaymentOrder order, bool hasLeft, bool isOver)
    {
        var now = time.GetUtcNow();
        var age = now - order.ReceivedAt;
        return isOver || age > NewsItem.CountsFor ? null : now + TimeSpan.FromTicks(Math.Clamp(age.Ticks / (hasLeft ? 10 : 60), ShortestWait.Ticks, LongestWait.Ticks));
    }

    private static Task<int> LookAgainAsync(GatewayDbContext database, PaymentOrder order, DateTimeOffset? at, CancellationToken cancellationToken) =>
        database.PaymentOrders.Where(one => one.Partner == order.Partner && one.Reference == order.Reference)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.LookAt, at), cancellationToken);

    [LoggerMessage(LogLevel.Warning, "{Bank} gave no answer about payment {Uetr}, so partner {Partner} doesn't hear yet what happened to it: {Error}. The gateway looks again.")]
    private partial void NoAnswer(string bank, Guid uetr, string partner, string error);

    [LoggerMessage(LogLevel.Error, "Something went wrong while the gateway looked what to tell partner {Partner} about its payment {Reference}. It looks again.")]
    private partial void CannotLook(string partner, string reference, Exception error);
}
