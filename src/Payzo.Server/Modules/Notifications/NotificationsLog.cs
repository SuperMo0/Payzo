using System.Diagnostics.Metrics;

namespace Payzo.Server.Modules.Notifications;

/// <summary>What became of a message.</summary>
internal enum MessageResult
{
    Sent,

    /// <summary>It didn't work, and is tried again.</summary>
    Failed,

    /// <summary>Nobody should get it any more.</summary>
    Dropped,
}

/// <summary>
/// What the operator can see about messages: metrics and log lines, never with anything about a person, and without the address of a
/// phone. The names are fixed, because alarms are set on them (#56). How many events were set aside, <c>EventsLog</c> says.
/// </summary>
internal sealed partial class NotificationsLog
{
    /// <summary>The meter with all of them.</summary>
    public const string Meter = "Payzo.Notifications";

    private readonly ILogger<NotificationsLog> _logger;
    private readonly Counter<long> _messages;

    public NotificationsLog(ILogger<NotificationsLog> logger, IMeterFactory meters)
    {
        _logger = logger;
        _messages = meters.Create(Meter).CreateCounter<long>("payzo.notifications.messages", description: "Messages to phones, by what became of them.");
    }

    public void Finished(MessageResult result) => _messages.Add(1, new KeyValuePair<string, object?>("result", $"{result}"));

    /// <param name="why">A status or the kind of an exception. Never its text, which can have the phone's address in it.</param>
    public void Failed(Guid messageId, string why)
    {
        Finished(MessageResult.Failed);
        CannotSend(messageId, why);
    }

    [LoggerMessage(LogLevel.Warning, "Couldn't send message {MessageId}: {Why}. It is tried again.", EventName = "MessageNotSent")]
    private partial void CannotSend(Guid messageId, string why);

    [LoggerMessage(LogLevel.Warning, "Message {MessageId} was refused for good, and is dropped: {Why}.", EventName = "MessageRefused")]
    public partial void NobodyTakes(Guid messageId, string why);

    [LoggerMessage(
        LogLevel.Warning, "A browser gets its notifications from {Service}, which isn't in the list of those that Payzo sends to. If it is a real one, add it to Push:Services.",
        EventName = "UnknownPushService")]
    public partial void UnknownService(string? service);

    [LoggerMessage(LogLevel.Error, "The address of phone {PhoneId} can't be read, so it gets no notifications. Somebody has moved or changed it in the database.", EventName = "PhoneNotReadable")]
    public partial void PhoneNotReadable(Guid phoneId);
}
