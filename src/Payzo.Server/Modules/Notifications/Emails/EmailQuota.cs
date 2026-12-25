using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>
/// Counts every email right before it goes out, all workers together. What has no room isn't sent, also not on the next day: that one would
/// begin with what was left over from this one. A try that surely didn't work doesn't count.
/// </summary>
internal sealed class EmailQuota(RateLimits limits, EmailSecrets secrets, IOptions<EmailSettings> settings, NotificationsLog log)
{
    /// <summary>A day of the clock in UTC.</summary>
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <param name="address">Where it goes. It gets only so many, whoever asks (<see cref="TryOutcome.TooMany"/>).</param>
    public Task<TryResult> SendCodeAsync(string address, Func<Task<TryResult>> send) =>
        SendAsync(settings.Value.MostADay, new($"email-codes-to/{secrets.HashOfMailbox(address)}", settings.Value.MostCodesADayToAddress, Day), send);

    /// <summary>A receipt leaves something for codes.</summary>
    public Task<TryResult> SendReceiptAsync(Guid customer, Func<Task<TryResult>> send) =>
        SendAsync(settings.Value.MostADay - settings.Value.KeptForCodes, new($"receipts/{customer}", settings.Value.MostReceiptsADay, Day), send);

    private async Task<TryResult> SendAsync(int mostOfAll, Quota own, Func<Task<TryResult>> send)
    {
        // Those of everybody first. If both are used up, that one has to say no: the other would tell that somebody else has asked for this address.
        var counted = await limits.TakeAllAsync(new("emails", mostOfAll, Day), own);
        if (counted is not [var inAll, var inOwn])
        {
            if (counted[0].IsOf(own))
            {
                return new(TryOutcome.TooMany); // nobody has to do anything about it
            }

            var alsoCodes = mostOfAll == settings.Value.MostADay;
            log.EmailsPaused((await limits.TakeAsync($"emails-told/{(alsoCodes ? "all" : "receipts")}", 1, Day)).IsAllowed, alsoCodes, settings.Value.MostADay);
            return new(TryOutcome.NotWanted);
        }

        var result = await send();
        if (result.Outcome is TryOutcome.Failed or TryOutcome.NotWanted)
        {
            await limits.GiveBackAsync(inAll);
        }

        // For the provider a refusal counts too, but no mailbox gets fuller by it. If it counted here, an address that is always refused would one day
        // look as if codes went there, and that would tell of whoever has asked for it before.
        if (result.Outcome is not (TryOutcome.Taken or TryOutcome.Unanswered))
        {
            await limits.GiveBackAsync(inOwn);
        }

        return result;
    }
}
