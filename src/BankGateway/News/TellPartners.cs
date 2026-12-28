using BankGateway.Database;
using BankGateway.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Quartz;

namespace BankGateway.News;

/// <summary>
/// Looks every second whether there is something to tell a partner. Every copy of the gateway does this, and the next look begins also if this one
/// still waits for somebody: each row is taken only once. When there is nothing to do, it is one small question to the database.
/// </summary>
internal sealed class TellPartners(GatewayDbContext database, PaymentNews news, NewsSender sender, IOptions<GatewaySettings> settings, TimeProvider time) : IJob
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        if (settings.Value.PartnersToTell is not [_, ..] partners)
        {
            return;
        }

        var now = time.GetUtcNow();
        var due = await database.Database.SqlQuery<Due>(
            $"""
            select exists (select from gateway.payment_orders where look_at <= {now} and partner = any({partners})) as orders,
              exists (select from gateway.news where try_at <= {now} and partner = any({partners})) as news
            """).SingleAsync(cancellationToken);
        await Task.WhenAll(
        [
            .. due.Orders ? [news.LookAsync(partners, cancellationToken)] : Array.Empty<Task>(),
            .. due.News ? partners.Select(partner => sender.SendDueAsync(settings.Value.FindPartner(partner), alsoAgain: true, cancellationToken)) : [],
        ]);
    }

    /// <param name="Orders">Whether somebody has to look what has happened to a payment.</param>
    /// <param name="News">Whether a message waits.</param>
    private sealed record Due(bool Orders, bool News);
}
