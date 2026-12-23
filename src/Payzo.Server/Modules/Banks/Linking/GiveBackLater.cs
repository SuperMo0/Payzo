using Quartz;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// Looks every minute for permissions that a bank hasn't taken back yet. Every copy of the server does this, and
/// <see cref="UnusedPermissions.GiveBackDueAsync"/> keeps them out of each other's way. Quartz logs what goes wrong, such as a
/// database that doesn't answer, and comes again a minute later.
/// </summary>
[DisallowConcurrentExecution]
internal sealed class GiveBackLater(UnusedPermissions permissions) : IJob
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) => await permissions.GiveBackDueAsync(cancellationToken);
}
