using System.Linq.Expressions;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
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
/// Takes care of every payment that has no ending yet, and of those with an ending of which a bank has said something since, on each copy of the server. All it knows is in the database, so it goes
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
    /// Shows this transaction which payments somebody has to take care of, whoever they belong to (the policy <c>unfinished</c>). Nothing
    /// but their ids, their payers and their banks is read that way, and how many there are. Everything else is done in a scope
    /// for the payer.
    /// </summary>
    public const string LooksForUnfinishedSetting = "payzo.looks_for_unfinished";

    /// <summary>How many are read from the database in one look. The next look finds the others.</summary>
    private const int InOneLook = 100;

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CountEvery = TimeSpan.FromSeconds(30);

    /// <summary>With the same words as the table's index, so that PostgreSQL uses it (<see cref="Payment.NeedsCare"/>).</summary>
    private static readonly Expression<Func<Payment, bool>> NeedsCare =
        payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled || payment.ToldAt != null;

    private static readonly Expression<Func<Payment, bool>> IsUnfinished =
        payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking || payment.State == PaymentState.Settled;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var (running, counting, countNext) = (new List<Task>(), Task.CompletedTask, time.GetUtcNow());
        try
        {
            while (true)
            {
                running.RemoveAll(task => task.IsCompleted);
                var isAnyLeft = false;
                foreach (var payment in await TryAsync(FindDueAsync, stoppingToken) ?? [])
                {
                    if (places.TryTake(payment.Bank, payment.IsNew, payment.HasEnded) is { } place)
                    {
                        running.Add(CarryAsync(payment, place, stoppingToken));
                    }
                    else
                    {
                        isAnyLeft = true;
                    }
                }

                // Beside the payments, so that none of them waits for it. If counting fails or takes long, it is only the metrics that are old.
                if (counting.IsCompleted && time.GetUtcNow() >= countNext)
                {
                    countNext = time.GetUtcNow() + CountEvery;
                    running.Add(counting = CountAsync(stoppingToken));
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
    private async Task<T?> TryAsync<T>(Func<IQueryable<Payment>, IBankPayments, CancellationToken, Task<T>> look, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await database.Database.ExecuteSqlAsync($"select set_config({LooksForUnfinishedSetting}, 'yes', true)", cancellationToken);
            return await look(database.Payments, scope.ServiceProvider.GetRequiredService<IBankPayments>(), cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            CannotLook(error);
            return null;
        }
    }

    private async Task<IReadOnlyList<DuePayment>> FindDueAsync(IQueryable<Payment> payments, IBankPayments banks, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var (full, onlyForNew, notForEnded) = places.Look();
        // Only what was approved after this can still be sent (PaymentCarrier). Each connection has its own time for that.
        string[] all = [.. banks.All];
        DateTimeOffset[] sendsSince = [.. all.Select(bank => now - banks.TimesOf(bank).SendFor)];
        return await payments.Where(NeedsCare)
            .Where(payment => payment.NextAt <= now && !full.Contains(payment.FromBank))
            .Select(payment => new
            {
                payment.Id,
                payment.CustomerId,
                payment.FromBank,
                payment.NextAt,
                WasSent = payment.SentAt != null,
                HasEnded = payment.State != PaymentState.Sending && payment.State != PaymentState.Checking && payment.State != PaymentState.Settled,
                IsNew = (payment.State == PaymentState.Sending || payment.State == PaymentState.Checking) && payment.HeardAt == null && all.Contains(payment.FromBank) && payment.ApprovedAt > sendsSince[Array.IndexOf(all, payment.FromBank)],
            })
            .Where(payment => payment.IsNew || !onlyForNew.Contains(payment.FromBank))
            .Where(payment => !payment.HasEnded || !notForEnded.Contains(payment.FromBank))
            // Of the new ones, those that never went out come first: a bank that is only slow may have the others already.
            // Those that have ended come last: whatever a bank says about them, nobody is waiting for it.
            .OrderBy(payment => !payment.IsNew).ThenBy(payment => payment.HasEnded).ThenBy(payment => payment.IsNew && payment.WasSent).ThenBy(payment => payment.NextAt)
            .Take(InOneLook)
            .Select(payment => new DuePayment(payment.Id, payment.CustomerId, payment.FromBank, payment.IsNew, payment.HasEnded))
            .ToListAsync(cancellationToken);
    }

    private async Task CountAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await TryAsync(CountUnfinishedAsync, cancellationToken) is { } counted)
            {
                log.Counted(counted);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task<IReadOnlyList<UnfinishedPayments>> CountUnfinishedAsync(IQueryable<Payment> payments, IBankPayments banks, CancellationToken cancellationToken) =>
        await payments.Where(IsUnfinished)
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

    /// <param name="IsNew">Whether it can still be sent, and its bank has never shown that it has it.</param>
    /// <param name="HasEnded">Whether it has an ending, and is here only because a bank has said something about it since.</param>
    private sealed record DuePayment(Guid Id, Guid Payer, string Bank, bool IsNew, bool HasEnded);

    [LoggerMessage(LogLevel.Error, "Couldn't look for payments that have to be sent or asked about.")]
    private partial void CannotLook(Exception error);

    [LoggerMessage(LogLevel.Error, "Something went wrong while taking care of payment {PaymentId}. It stays as it is, and is tried again.")]
    private partial void CannotCarry(Guid paymentId, Exception error);
}
