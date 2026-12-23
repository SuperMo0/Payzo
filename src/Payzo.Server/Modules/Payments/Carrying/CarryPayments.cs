using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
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
    IServiceScopeFactory scopes, PaymentSignal signal, PaymentLog log, IOptions<PaymentsSettings> settings, TimeProvider time, ILogger<CarryPayments> logger)
    : BackgroundService
{
    /// <summary>
    /// Shows this transaction which payments aren't finished, whoever they belong to (the policy <c>unfinished</c>). Nothing
    /// but their ids, their payers and their banks is read that way, and how many there are. Everything else is done in a scope for the payer.
    /// </summary>
    public const string LooksForUnfinishedSetting = "payzo.looks_for_unfinished";

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(30);

    private static readonly Expression<Func<Payment, bool>> IsUnfinished =
        payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled;

    private readonly SemaphoreSlim _places = new(settings.Value.AtOnce);

    /// <summary>How many payments from each bank this copy takes care of now.</summary>
    private readonly ConcurrentDictionary<string, int> _fromBank = new();

    private DateTimeOffset _countNext;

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
                    if (!IsFull(payment.Bank)) // the others from there stay due
                    {
                        await _places.WaitAsync(stoppingToken);
                        running.Add(CarryAsync(payment, stoppingToken));
                    }
                }

                await signal.WaitAsync(LookEvery, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await Task.WhenAll(running); // each gives its payment back, so that another copy goes on at once
        }
    }

    private bool IsFull(string bank) => _fromBank.GetValueOrDefault(bank) >= 100 * settings.Value.AtOnceForOneBank;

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

        var full = _fromBank.Keys.Where(IsFull).ToList();
        return await database.Payments
            .Where(IsUnfinished)
            .Where(payment => payment.NextAt <= now && !full.Contains(payment.FromBank))
            .OrderBy(payment => payment.NextAt)
            .Take(settings.Value.AtOnce)
            .Select(payment => new DuePayment(payment.Id, payment.CustomerId, payment.FromBank))
            .ToListAsync(cancellationToken);
    }

    private async Task CarryAsync(DuePayment payment, CancellationToken cancellationToken)
    {
        _fromBank.AddOrUpdate(payment.Bank, 1, (_, now) => now + 1);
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
            if (_fromBank.AddOrUpdate(payment.Bank, 0, (_, now) => now - 1) == settings.Value.AtOnceForOneBank - 1)
            {
                signal.Wake(); // it was full, so more of its payments can be waiting
            }
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _places.Dispose();
    }

    private sealed record DuePayment(Guid Id, Guid Payer, string Bank);

    [LoggerMessage(LogLevel.Error, "Couldn't look for payments that have to be sent or asked about.")]
    private partial void CannotLook(Exception error);

    [LoggerMessage(LogLevel.Error, "Something went wrong while taking care of payment {PaymentId}. It stays as it is, and is tried again.")]
    private partial void CannotCarry(Guid paymentId, Exception error);
}
