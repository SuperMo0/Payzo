using Payzo.Server.Modules.Notifications.Phones;

namespace Payzo.Server.Modules.Notifications.Sending;

/// <param name="Id">Ours. A phone that gets it twice, because an answer was lost, shows it once.</param>
/// <param name="About">What it is about. While the phone is off, only the newest one about the same thing waits for it.</param>
/// <param name="Json">What the browser reads, as <see cref="PushContent"/> writes it.</param>
internal sealed record PushNotification(Guid Id, Guid About, string Json)
{
    /// <summary>Never what it says.</summary>
    public override string ToString() => $"{Id}";
}

/// <summary>Sends a notification to one phone. Whatever goes wrong there is an answer and no exception.</summary>
internal interface IPushSender
{
    Task<TryResult> SendAsync(ReachablePhone phone, PushNotification notification, CancellationToken cancellationToken);
}
