using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Counts every email right before it goes out, all workers together. What has no room isn't sent, also not on the next day: that one would
/// begin with what was left over from this one. One that couldn't be sent doesn't count.
/// </summary>
internal sealed class EmailQuota(RateLimits limits, EmailSecrets secrets, IOptions<EmailSettings> settings, NotificationsLog log)
{
    /// <summary>A day of the clock in UTC.</summary>
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <param name="address">Where it goes. It gets only so many, whoever asks, and nobody is told that others have asked for it.</param>
    public Task<SendResult> SendCodeAsync(string address, Func<Task<SendResult>> send) =>
        SendAsync(settings.Value.MostADay, new($"email-codes-to/{secrets.HashOfMailbox(address)}", settings.Value.MostCodesADayToAddress, Day), send);

    /// <summary>A receipt leaves something for codes.</summary>
    public Task<SendResult> SendReceiptAsync(Guid customer, Func<Task<SendResult>> send) =>
        SendAsync(settings.Value.MostADay - settings.Value.KeptForCodes, new($"receipts/{customer}", settings.Value.MostReceiptsADay, Day), send);

    private async Task<SendResult> SendAsync(int mostOfAll, Quota own, Func<Task<SendResult>> send)
    {
        var all = new Quota("emails", mostOfAll, Day);
        var counted = await limits.TakeAllAsync(all, own);
        if (counted.FirstOrDefault(limit => !limit.IsAllowed) is { } full)
        {
            if (full.Counter == counted[0].Counter && full.Counter.StartsWith($"rate-limit:{all.What}:", StringComparison.Ordinal))
            {
                var alsoCodes = mostOfAll == settings.Value.MostADay;
                log.EmailsPaused((await limits.TakeAsync($"emails-told/{(alsoCodes ? "all" : "receipts")}", 1, Day)).IsAllowed, alsoCodes, settings.Value.MostADay);
            }

            return new(SendOutcome.NotWanted);
        }

        var result = await send();
        if (result.Outcome == SendOutcome.Failed)
        {
            await limits.GiveBackAsync(counted);
        }

        return result;
    }
}
