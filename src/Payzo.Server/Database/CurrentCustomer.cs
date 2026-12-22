using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Payzo.Server.Database;

/// <summary>
/// The customer this request is for. Each transaction tells the database who that is, and the database
/// then shows only that customer's rows (<see cref="RowLevelSecurity"/>).
/// </summary>
internal sealed class CurrentCustomer
{
    private Guid? _id;

    public bool IsKnown => _id is not null;

    /// <summary>Behind an endpoint for signed-in people there is always one.</summary>
    public Guid Id => _id ?? throw new InvalidOperationException("Nobody is signed in.");

    /// <summary>Counts for the transactions that start after it.</summary>
    public void Set(Guid id) => _id = id;
}

/// <summary>
/// Tells every transaction whose rows it may see, and refuses queries outside a transaction. The setting
/// ends with the transaction, so a connection that goes back to the pool never carries it to the next request.
/// </summary>
internal sealed class CurrentCustomerInterceptor(CurrentCustomer customer) : DbCommandInterceptor, IDbTransactionInterceptor
{
    public async ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken)
    {
        if (customer.IsKnown)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = result;
            command.CommandText = $"select set_config('{RowLevelSecurity.CustomerSetting}', @customer, true)";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "customer";
            parameter.Value = customer.Id.ToString();
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return result;
    }

    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result) =>
        throw new NotSupportedException("Start transactions with BeginTransactionAsync.");

    public override InterceptionResult<DbCommand> CommandCreating(
        CommandCorrelatedEventData eventData, InterceptionResult<DbCommand> result) =>
        eventData.CommandSource == CommandSource.Migrations || eventData.Context?.Database.CurrentTransaction is not null
            ? result
            : throw new InvalidOperationException(
                "Start a transaction first (Database.BeginTransactionAsync). Without one, the database doesn't know "
                + "whose rows this query may see, and shows none.");
}
