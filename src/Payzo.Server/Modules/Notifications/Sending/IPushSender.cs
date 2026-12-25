using Payzo.Server.Modules.Notifications.Phones;

namespace Payzo.Server.Modules.Notifications.Sending;

/// <param name="Id">Ours. A phone that gets it twice, because an answer was lost, shows it once.</param>
/// <param name="Payment">What it is about. A newer notification about the same payment takes the place of an older one.</param>
/// <param name="Json">What the browser reads, as <see cref="PushContent"/> writes it.</param>
internal sealed record PushNotification(Guid Id, Guid Payment, string Json)
{
    /// <summary>Never what it says.</summary>
    public override string ToString() => $"{Id}";
}

internal enum PushOutcome
{
    /// <summary>Whoever carries notifications to this phone took it.</summary>
    Taken,

    /// <summary>The phone gets none any more, for example because somebody deleted the app. It never will under this address.</summary>
    Gone,

    /// <summary>They don't want this message, and won't want it later either. The phone may well get the next one.</summary>
    Refused,

    /// <summary>It can work in a while.</summary>
    Failed,
}

/// <param name="Why">What went wrong, without anything about the phone.</param>
/// <param name="Wait">How long to leave them alone, if they said so.</param>
internal sealed record PushResult(PushOutcome Outcome, string? Why = null, TimeSpan? Wait = null);

/// <summary>Sends a notification to one phone. Whatever goes wrong there is an answer and no exception.</summary>
internal interface IPushSender
{
    Task<PushResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken);
}
