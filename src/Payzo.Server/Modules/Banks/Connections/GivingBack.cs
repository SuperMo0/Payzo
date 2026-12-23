namespace Payzo.Server.Modules.Banks.Connections;

internal static partial class GivingBack
{
    /// <summary>While a person waits, this is no reason to let them wait for long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>Tells the bank once that Payzo doesn't use its permission. If the bank doesn't hear it, the log says so.</summary>
    /// <param name="patience">How long the bank has to answer. Leave it out while a person waits.</param>
    /// <param name="cancellationToken">Stops waiting for the bank, for example because this server stops.</param>
    /// <returns>Whether the bank has heard it.</returns>
    public static async Task<bool> TryGiveBackAsync(
        this IBankConnection connection, string access, ILogger logger, TimeSpan? patience, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience ?? Patience);
        try
        {
            await connection.GiveBackAsync(access, limit.Token);
            return true;
        }
        catch (Exception error)
        {
            // Whatever it is: Payzo has stopped using the permission, and that worked. Nor may one bank hold up the others.
            logger.NotGivenBack(connection.Id, $"{error.GetType().Name}: {error.Message}");
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning, "The connection {Connection} couldn't be told that Payzo doesn't use a permission: {Detail}")]
    private static partial void NotGivenBack(this ILogger logger, string connection, string detail);
}
