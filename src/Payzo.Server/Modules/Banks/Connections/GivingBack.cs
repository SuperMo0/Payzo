namespace Payzo.Server.Modules.Banks.Connections;

internal static partial class GivingBack
{
    /// <summary>While a person waits, this is no reason to let them wait for long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Tells the bank that Payzo doesn't use its permission. If the bank doesn't hear it, the permission stays open there
    /// for up to a year, and the log says so.
    /// </summary>
    /// <param name="patience">How long the bank has to answer. Leave it out while a person waits.</param>
    /// <returns>Whether the bank has heard it.</returns>
    public static async Task<bool> TryGiveBackAsync(this IBankConnection connection, string access, ILogger logger, TimeSpan? patience = null)
    {
        using var limit = new CancellationTokenSource(patience ?? Patience);
        try
        {
            await connection.GiveBackAsync(access, limit.Token);
            return true;
        }
        catch (Exception error) when (error is BankConnectionException or OperationCanceledException or HttpRequestException)
        {
            logger.NotGivenBack(connection.Id, error.Message);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning, "The connection {Connection} couldn't be told that Payzo doesn't use a permission: {Detail}")]
    private static partial void NotGivenBack(this ILogger logger, string connection, string detail);
}
