using DotNetCore.CAP;
using DotNetCore.CAP.Transport;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Payzo.Server.Events;

/// <summary>
/// Saves events, and nothing more. The worker publishes them (<see cref="PublishEvents"/>). So whoever saves something never
/// waits for Kafka, and doesn't notice when it is down.
/// </summary>
internal sealed class Outbox(ICapPublisher events, IDispatcher dispatcher, Microsoft.Extensions.Options.IOptions<Payzo.Server.Database.ConnectionStrings> connections)
{
    /// <summary>
    /// Saves an event in the transaction of what it is about. So none is ever lost, and none is about something that wasn't saved.
    /// </summary>
    /// <param name="database">In the middle of that transaction.</param>
    public async Task AddAsync<TEvent>(DatabaseFacade database, TEvent what, CancellationToken cancellationToken)
        where TEvent : class, IEvent
    {
        var transaction = database.CurrentTransaction ?? throw new InvalidOperationException("An event belongs into the transaction of what it is about.");
        // Counts only for this call and what it calls. Nobody disposes it, because that would end the transaction.
        events.Transaction = new LeftToTheWorker(dispatcher) { DbTransaction = transaction.GetDbTransaction() };
        await events.PublishAsync(TEvent.Topic, what, cancellationToken: cancellationToken);
    }

    public async Task AddAloneAsync<TEvent>(DatabaseFacade database, TEvent what, CancellationToken cancellationToken)
        where TEvent : class, IEvent
    {
        await using var connection = new Npgsql.NpgsqlConnection(connections.Value.Payzo);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        events.Transaction = new LeftToTheWorker(dispatcher) { DbTransaction = transaction };
        await events.PublishAsync(TEvent.Topic, what, cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// CAP takes such an object from whoever saves an event. Its own one also commits, and then sends the event to Kafka right
    /// away, while the person who pays is waiting. This one does neither.
    /// </summary>
    private sealed class LeftToTheWorker(IDispatcher dispatcher) : CapTransactionBase(dispatcher)
    {
        private const string NotHere = "Whoever has started the transaction ends it.";

        public override void Commit() => throw new NotSupportedException(NotHere);

        public override Task CommitAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(NotHere);

        public override void Rollback() => throw new NotSupportedException(NotHere);

        public override Task RollbackAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException(NotHere);
    }
}
