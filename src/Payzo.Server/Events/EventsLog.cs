using System.Diagnostics.Metrics;

namespace Payzo.Server.Events;

/// <param name="Unpublished">How many events Kafka doesn't have yet.</param>
/// <param name="Oldest">How long the oldest of them has been waiting.</param>
/// <param name="Untold">How many Kafka has brought about which somebody still has to be told. It is tried again.</param>
/// <param name="SetAside">How many were tried too often or can't be read, and wait for somebody to look at them.</param>
internal sealed record EventCounts(long Unpublished, TimeSpan Oldest, long Untold, long SetAside);

/// <summary>
/// What the operator can see about events, with fixed names, because alarms are set on them (#56). The numbers stay up until the
/// problem is solved, so nobody has to have seen a log line.
/// </summary>
internal sealed partial class EventsLog
{
    /// <summary>The meter with all of them.</summary>
    public const string Meter = "Payzo.Events";

    private readonly ILogger<EventsLog> _logger;
    private EventCounts? _counts;
    private bool _isKafkaDown;

    public EventsLog(ILogger<EventsLog> logger, IMeterFactory meters)
    {
        _logger = logger;
        var meter = meters.Create(Meter);
        meter.CreateObservableGauge("payzo.events.unpublished", () => Now(counts => counts.Unpublished), description: "Saved events that Kafka doesn't have yet.");
        meter.CreateObservableGauge("payzo.events.oldest", () => Now(counts => counts.Oldest.TotalSeconds), unit: "s", description: "How long the oldest of them has been waiting.");
        meter.CreateObservableGauge("payzo.events.untold", () => Now(counts => counts.Untold), description: "Events about which somebody still has to be told. For moments that is normal.");
        meter.CreateObservableGauge("payzo.events.set_aside", () => Now(counts => counts.SetAside), description: "Events that were tried too often, or that nobody can read. Somebody has to look at them.");

        // Nothing before the first count: a zero would say that all is well.
        IEnumerable<Measurement<T>> Now<T>(Func<EventCounts, T> what)
            where T : struct => _counts is { } counts ? [new(what(counts))] : [];
    }

    public void Counted(EventCounts counts) => _counts = counts;

    /// <summary>Said once for each outage, and once when it is over.</summary>
    public void KafkaAnswers(bool answers)
    {
        if (answers == _isKafkaDown)
        {
            _isKafkaDown = !answers;
            if (answers)
            {
                KafkaIsBack();
            }
            else
            {
                KafkaIsDown();
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Kafka takes no events. They wait in the database, payments go on, and messages come late.", EventName = "KafkaDown")]
    private partial void KafkaIsDown();

    [LoggerMessage(LogLevel.Information, "Kafka takes events again.", EventName = "KafkaBack")]
    private partial void KafkaIsBack();

    [LoggerMessage(LogLevel.Error, "Couldn't look for events that have to be published. It is tried again.", EventName = "EventsNotFound")]
    public partial void CannotLook(Exception error);

    [LoggerMessage(LogLevel.Error, "Kafka doesn't take event {EventId}: {Why}. It waits, and the others go on.", EventName = "EventRefused")]
    public partial void KafkaRefuses(string eventId, string why);

    [LoggerMessage(
        LogLevel.Critical, "Nobody can read event {EventId} ({Topic}), so it is set aside. \"events set-aside\" shows it, and once it is repaired, \"events try-again\" tries it once more.",
        EventName = "EventNotReadable")]
    public partial void CannotRead(long eventId, string topic);

    [LoggerMessage(
        LogLevel.Critical, "An event ({Topic}) was tried too often, and is set aside. \"events set-aside\" lists it, and \"events try-again\" tries it once more.",
        EventName = "EventSetAside")]
    public partial void SetAside(string topic);
}
