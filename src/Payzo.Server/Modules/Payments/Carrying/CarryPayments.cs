using System.Linq.Expressions;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

/// <summary>Tells this copy of the server that there is a payment to send, so that nobody waits for the next look.</summary>
internal sealed class PaymentSignal
{
    private readonly Channel<bool> _news = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Wake() => _news.Writer.TryWrite(true);

    /// <summary>Waits for the signal, but not longer than this.</summary>
    public async Task WaitAsync(TimeSpan atMost, TimeProvider time, CancellationToken cancellationToken)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await Task.WhenAny(Task.Delay(atMost, time, enough.Token), _news.Reader.WaitToReadAsync(enough.Token).AsTask());
        await enough.CancelAsync();
        _news.Reader.TryRead(out _);
        cancellationToken.ThrowIfCancellationRequested();
    }
}

/// <summary>
/// Takes care of every payment that has no ending yet, on each copy of the server. All it knows is in the database, so it goes
/// on after a restart where it was. The copies share the work: whoever takes a payment moves its time a little ahead.
/// </summary>
/// <remarks>
/// It is a loop, and not a job of Quartz.NET as other work at fixed times: each payment has its own time, and the person who
/// has just paid is watching.
/// </remarks>
internal sealed partial class CarryPayments(
    IServiceScopeFactory scopes, BankPlaces places, PaymentSignal signal, PaymentLog log, TimeProvider time, ILogger<CarryPayments> logger) : BackgroundService
{
    /// <summary>
    /// Shows this transaction which payments aren't finished, whoever they belong to (the policy <c>unfinished</c>). Nothing
    /// but their ids, their payers and their banks is read that way, and how many there are. Everything else is done in a scope
    /// for the payer.
    /// </summary>
    public const string LooksForUnfinishedSetting = "payzo.looks_for_unfinished";

    /// <summary>How many are read from the database in one look. The next look finds the others.</summary>
    private const int InOneLook = 100;

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(30);

    private static readonly Expression<Func<Payment, bool>> IsUnfinished =
        payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled;

    private DateTimeOffset _countNext;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        try
        {
            while (true)
            {
                running.RemoveAll(task => task.IsCompleted);
                var isAnyLeft = false;
                foreach (var payment in await TryAsync(FindDueAsync, stoppingToken) ?? [])
                {
                    if (places.TryTake(payment.Bank, payment.IsNew) is { } place)
                    {
                        running.Add(CarryAsync(payment, place, stoppingToken));
                    }
                    else
                    {
                        isAnyLeft = true;
                    }
                }

                // Whoever sends comes first. If counting fails or takes long, it is only the metrics that are old.
                if (!isAnyLeft && time.GetUtcNow() >= _countNext)
                {
                    if (await TryAsync(CountAsync, stoppingToken) is { } counted)
                    {
                        log.Counted(counted);
                    }

                    _countNext = time.GetUtcNow() + (CountEvery / 1_000);
                }

                if (!isAnyLeft) // otherwise the next look leaves that bank out, and finds what stood behind it
                {
                    await signal.WaitAsync(LookEvery, time, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await Task.WhenAll(running); // each gives its payment back, so that another copy goes on at once
        }
    }

    /// <summary>
    /// Looks into the database for all customers. If it doesn't answer, for example, nothing is lost, and the next look comes soon.
    /// </summary>
    private async Task<T?> TryAsync<T>(Func<IQueryable<Payment>, CancellationToken, Task<T>> look, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await database.Database.ExecuteSqlAsync($"select set_config({LooksForUnfinishedSetting}, 'yes', true)", cancellationToken);
            return await look(database.Payments.Where(IsUnfinished), cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            CannotLook(error);
            return null;
        }
    }

    private async Task<IReadOnlyList<DuePayment>> FindDueAsync(IQueryable<Payment> unfinished, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now >= _countNext)
        {
            log.Counted(await CountAsync(unfinished, cancellationToken));
        }

        var (full, onlyForNew) = places.Look();
        return await unfinished
            .Where(payment => payment.NextAt <= now && !full.Contains(payment.FromBank) && (payment.SentAt == null || !onlyForNew.Contains(payment.FromBank)))
            .OrderBy(payment => payment.SentAt != null).ThenBy(payment => payment.NextAt)
            .Take(InOneLook)
            .Select(payment => new DuePayment(payment.Id, payment.CustomerId, payment.FromBank, payment.SentAt == null))
            .ToListAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<UnfinishedPayments>> CountAsync(IQueryable<Payment> unfinished, CancellationToken cancellationToken) =>
        await unfinished
            .GroupBy(payment => new { payment.State, payment.FromBank })
            .Select(some => new UnfinishedPayments(some.Key.State, some.Key.FromBank, some.LongCount(), some.Min(payment => payment.ApprovedAt)))
            .ToListAsync(cancellationToken);

    private async Task CarryAsync(DuePayment payment, BankPlaces.Place place, CancellationToken cancellationToken)
    {
        try
        {
            await using var payers = scopes.CreateScopeFor(payment.Payer);
            await payers.ServiceProvider.GetRequiredService<PaymentCarrier>().CarryAsync(payment.Id, place, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            CannotCarry(payment.Id, error); // the others go on, and this one gets its next turn after a while
        }
        finally
        {
            place.Dispose();
        }
    }

    /// <param name="IsNew">Whether it was never sent.</param>
    private sealed record DuePayment(Guid Id, Guid Payer, string Bank, bool IsNew);

    [LoggerMessage(LogLevel.Error, "Couldn't look for payments that have to be sent or asked about.")]
    private partial void CannotLook(Exception error);

    [LoggerMessage(LogLevel.Error, "Something went wrong while taking care of payment {PaymentId}. It stays as it is, and is tried again.")]
    private partial void CannotCarry(Guid paymentId, Exception error);
}
