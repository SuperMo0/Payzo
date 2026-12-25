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

/// <summary>Sends a notification to one phone. Whatever goes wrong there is an answer and no exception.</summary>
internal interface IPushSender
{
    Task<SendResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken);
}
