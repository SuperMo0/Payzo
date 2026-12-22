namespace Payzo.Server.Modules.Banks.Connections;

internal static partial class GivingBack
{
    /// <summary>It is no reason to let the person wait for long.</summary>
    private static readonly TimeSpan Takes = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Tells the bank that Payzo doesn't use its permission. If the bank doesn't hear it, the permission stays open there
    /// for up to a year, and the log says so.
    /// </summary>
    /// <returns>Whether the bank has heard it.</returns>
    public static async Task<bool> TryGiveBackAsync(this IBankConnection connection, string access, ILogger logger)
    {
        using var limit = new CancellationTokenSource(Takes);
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
