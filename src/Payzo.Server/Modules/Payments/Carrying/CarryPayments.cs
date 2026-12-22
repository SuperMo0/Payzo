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
    IServiceScopeFactory scopes, PaymentSignal signal, PaymentLog log, TimeProvider time, ILogger<CarryPayments> logger) : BackgroundService
{
    /// <summary>
    /// Shows this transaction which payments aren't finished, whoever they belong to (the policy <c>unfinished</c>). Nothing
    /// but their ids and their payers is read that way, and how many there are. Everything else is done in a scope for the payer.
    /// </summary>
    public const string LooksForUnfinishedSetting = "payzo.looks_for_unfinished";

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(30);

    private static readonly Expression<Func<Payment, bool>> IsUnfinished =
        payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled;

    private DateTimeOffset _countNext;

    /// <summary>
    /// How many payments one copy takes care of at the same moment. Nearly all of that time is waiting for banks, so a silent
    /// bank must not take the places of all others too soon.
    /// </summary>
    private const int AtOnce = 32;

    private readonly SemaphoreSlim _places = new(AtOnce);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        try
        {
            while (true)
            {
                running.RemoveAll(task => task.IsCompleted);
                foreach (var payment in await FindDueAsync(stoppingToken))
                {
                    await _places.WaitAsync(stoppingToken);
                    running.Add(CarryAsync(payment, stoppingToken));
                }

                await signal.WaitAsync(LookEvery, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await Task.WhenAll(running); // each gives its payment back, so that another copy goes on at once
        }
    }

    private async Task<IReadOnlyList<DuePayment>> FindDueAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ReadDueAsync(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            CannotLook(error); // the database doesn't answer, for example. Nothing is lost, and the next look comes soon.
            return [];
        }
    }

    private async Task<IReadOnlyList<DuePayment>> ReadDueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({LooksForUnfinishedSetting}, 'yes', true)", cancellationToken);
        if (now >= _countNext)
        {
            log.Counted(await database.Payments
                .Where(IsUnfinished)
                .GroupBy(payment => new { payment.State, payment.FromBank })
                .Select(some => new UnfinishedPayments(some.Key.State, some.Key.FromBank, some.LongCount(), some.Min(payment => payment.ApprovedAt)))
                .ToListAsync(cancellationToken));
            _countNext = now + CountEvery;
        }

        return await database.Payments
            .Where(IsUnfinished)
            .Where(payment => payment.NextAt <= now)
            .OrderBy(payment => payment.NextAt)
            .Take(AtOnce)
            .Select(payment => new DuePayment(payment.Id, payment.CustomerId))
            .ToListAsync(cancellationToken);
    }

    private async Task CarryAsync(DuePayment payment, CancellationToken cancellationToken)
    {
        try
        {
            await using var payers = scopes.CreateScopeFor(payment.Payer);
            await payers.ServiceProvider.GetRequiredService<PaymentCarrier>().CarryAsync(payment.Id, cancellationToken);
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
            _places.Release();
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _places.Dispose();
    }

    private sealed record DuePayment(Guid Id, Guid Payer);

    [LoggerMessage(LogLevel.Error, "Couldn't look for payments that have to be sent or asked about.")]
    private partial void CannotLook(Exception error);

    [LoggerMessage(LogLevel.Error, "Something went wrong while taking care of payment {PaymentId}. It stays as it is, and is tried again.")]
    private partial void CannotCarry(Guid paymentId, Exception error);
}
