using System.Diagnostics.Metrics;
using Payzo.Server.Modules.Notifications.Telling;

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
/// phone or a mailbox. The names are fixed, because alarms are set on them (#56). How many events were set aside, <c>EventsLog</c> says.
/// </summary>
internal sealed partial class NotificationsLog
{
    /// <summary>The meter with all of them.</summary>
    public const string Meter = "Payzo.Notifications";

    private readonly ILogger<NotificationsLog> _logger;
    private readonly Counter<long> _messages;
    private readonly Counter<long> _paused;

    public NotificationsLog(ILogger<NotificationsLog> logger, IMeterFactory meters)
    {
        _logger = logger;
        var meter = meters.Create(Meter);
        _messages = meter.CreateCounter<long>("payzo.notifications.messages", description: "Messages to phones and emails, by what became of them.");
        _paused = meter.CreateCounter<long>("payzo.emails.paused", description: "Emails that nobody gets because those of the day are used up.");
    }

    public void Finished(MessageResult result, Channel channel) => _messages.Add(1, new("result", $"{result}"), new("channel", $"{channel}"));

    /// <param name="why">A status or the kind of an exception. Never its text, which can have an address in it.</param>
    public void Failed(Guid messageId, Channel channel, string why)
    {
        Finished(MessageResult.Failed, channel);
        CannotSend(messageId, why);
    }

    /// <summary>The log says it once a day, and the metric each time.</summary>
    /// <param name="isFirst">Whether this is the first one today.</param>
    /// <param name="alsoCodes">Whether what was kept for codes is used up too.</param>
    /// <param name="mostADay">How many there may be in a day.</param>
    public void EmailsPaused(bool isFirst, bool alsoCodes, int mostADay)
    {
        _paused.Add(1);
        if (isFirst && alsoCodes)
        {
            NoMoreEmails(mostADay);
        }
        else if (isFirst)
        {
            NoMoreReceipts(mostADay);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Couldn't send message {MessageId}: {Why}. It is tried again.", EventName = "MessageNotSent")]
    private partial void CannotSend(Guid messageId, string why);

    [LoggerMessage(LogLevel.Warning, "Message {MessageId} was refused for good, and is dropped: {Why}.", EventName = "MessageRefused")]
    public partial void NobodyTakes(Guid messageId, string why);

    [LoggerMessage(LogLevel.Warning, "Message {MessageId} has gone out, and the answer got lost: {Why}. It may have arrived, so it is dropped.", EventName = "MessageUnanswered")]
    public partial void NobodyAnswers(Guid messageId, string why);

    [LoggerMessage(
        LogLevel.Warning, "A browser gets its notifications from {Service}, which isn't in the list of those that Payzo sends to. If it is a real one, add it to Push:Services.",
        EventName = "UnknownPushService")]
    public partial void UnknownService(string? service);

    [LoggerMessage(LogLevel.Error, "The address of phone {PhoneId} can't be read, so it gets no notifications. Somebody has moved or changed it in the database.", EventName = "PhoneNotReadable")]
    public partial void PhoneNotReadable(Guid phoneId);

    [LoggerMessage(
        LogLevel.Critical, "No more receipts go out by email until tomorrow: the {MostADay} emails of a day (Email:MostADay) are used up, except for what is kept for codes.",
        EventName = "ReceiptsPaused")]
    private partial void NoMoreReceipts(int mostADay);

    [LoggerMessage(
        LogLevel.Critical, "No more emails go out until tomorrow, and nobody can add an address: all of the {MostADay} emails of a day (Email:MostADay) are used up.",
        EventName = "EmailsPaused")]
    private partial void NoMoreEmails(int mostADay);

    [LoggerMessage(LogLevel.Warning, "The email address of customer {CustomerId} takes no mail: {Why}. Nothing goes there until they confirm one again.", EventName = "EmailRefused")]
    public partial void EmailRefused(Guid customerId, string why);

    [LoggerMessage(LogLevel.Error, "The email address of customer {CustomerId} can't be read, so nothing goes there. Somebody has moved or changed it in the database.", EventName = "EmailNotReadable")]
    public partial void EmailNotReadable(Guid customerId);
}
