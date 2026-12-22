namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// Looks every minute for permissions that a bank hasn't taken back yet. Every copy of the server does this, and
/// <see cref="UnusedPermissions.GiveBackDueAsync"/> keeps them out of each other's way.
/// </summary>
internal sealed partial class GiveBackLater(IServiceScopeFactory scopes, TimeProvider time, ILogger<GiveBackLater> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<UnusedPermissions>().GiveBackDueAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                // Such as a database that doesn't answer. An error that gets out of here would stop the whole server.
                DidNotWork(error);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Looking for permissions to give back didn't work. The next try is in a minute.")]
    private partial void DidNotWork(Exception error);
}
