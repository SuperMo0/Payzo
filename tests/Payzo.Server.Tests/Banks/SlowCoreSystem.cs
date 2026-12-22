using System.Threading.Channels;
using BankGateway.CoreSystem;
using Microsoft.Extensions.DependencyInjection;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// What waits in a core system that does its work when a test says so. The pretend one of the test bank does it at once, but a
/// real one can be behind a queue: whoever sent an order gives up on the call, and the order is carried out all the same,
/// much later, or never.
/// </summary>
internal sealed class SlowCore
{
    private readonly Channel<WaitingOrder> _arrived = Channel.CreateUnbounded<WaitingOrder>();

    /// <summary>What hasn't been carried out yet, in the order in which it came.</summary>
    public List<WaitingOrder> Queue { get; } = [];

    /// <summary>Takes the place of both banks' core systems.</summary>
    public void Replace(IServiceCollection services)
    {
        foreach (var bank in (string[])["jasmine", "cloud"])
        {
            services.AddKeyedScoped<ICoreSystem>(bank, (provider, _) => new Adapter(Right(provider, bank), bank, _arrived.Writer));
        }
    }

    /// <summary>The next order that comes in. By then, the gateway waits for its answer.</summary>
    public async Task<WaitingOrder> ArrivesAsync(CancellationToken? cancellationToken = null)
    {
        var order = await _arrived.Reader.ReadAsync(cancellationToken ?? TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
        Queue.Add(order);
        return order;
    }

    /// <summary>
    /// Carries out one of the waiting orders, by the bank's own rules: once for each reference, within its time, and with the
    /// money that is there now. Whoever still waits for it gets the answer.
    /// </summary>
    public async Task<BookingOutcome> WorkAsync(TestBankServer bank, WaitingOrder order)
    {
        Queue.Remove(order);
        await using var scope = bank.Services.CreateAsyncScope();
        var answer = await Right(scope.ServiceProvider, order.Bank).BookAsync(order.Order, TestContext.Current.CancellationToken);
        order.Answer.TrySetResult(answer);
        return answer.Outcome;
    }

    private static PretendCoreSystem Right(IServiceProvider provider, string bank) => ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, bank);

    private sealed class Adapter(ICoreSystem right, string bank, ChannelWriter<WaitingOrder> arrives) : OtherCoreSystem(right)
    {
        public override async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
        {
            var waiting = new WaitingOrder(bank, order);
            await arrives.WriteAsync(waiting, cancellationToken);
            try
            {
                return await waiting.Answer.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                waiting.Left.TrySetResult();
            }
        }
    }
}

internal sealed class WaitingOrder(string bank, BookingOrder order)
{
    public string Bank => bank;

    public BookingOrder Order => order;

    public TaskCompletionSource<BookingAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Left { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The call takes too long, so the gateway gives up. The order stays where it is.</summary>
    public void TimeOut() => Answer.TrySetException(new TimeoutException("The core system didn't answer."));

    /// <summary>Waits until the gateway has noticed that nobody wants the answer any more.</summary>
    public Task IsLeftAsync() => Left.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
}
