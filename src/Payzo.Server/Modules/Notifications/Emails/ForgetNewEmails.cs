using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Deletes the addresses that nobody has confirmed within a day, whoever they belong to. The worker does it when it starts, and then every hour.
/// Quartz logs what goes wrong, and comes again.
/// </summary>
[DisallowConcurrentExecution]
internal sealed class ForgetNewEmails(NotificationsDbContext database) : IJob
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken); // for no customer
        // It looks as if this deleted all of them. But the policy unconfirmed_for_a_day lets only the old ones go. It shows the worker none, so
        // this must not name a column: PostgreSQL would then want to see the row first, and delete nothing.
        await database.Database.ExecuteSqlAsync($"delete from notifications.new_emails where asked_at < now() - interval '1 day'", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
