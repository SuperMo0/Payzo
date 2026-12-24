using System.ComponentModel.DataAnnotations;

namespace Payzo.Server.Events;

/// <summary>How the worker deals with events. Checked at start-up.</summary>
internal sealed class EventsSettings
{
    public const string Section = "Events";

    /// <summary>
    /// How long an event stays after it was published. Kafka can lose one that it already took, and until then it can be sent
    /// again (docs/adr/0007-backups.md).
    /// </summary>
    [Range(typeof(TimeSpan), "1.00:00:00", "30.00:00:00")]
    public TimeSpan KeepFor { get; init; } = TimeSpan.FromDays(7);

    /// <summary>
    /// How soon what went wrong is tried again. It has to be longer than telling somebody something can take, or the same event is
    /// in two hands at once.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "01:00:00")]
    public TimeSpan TryAgainEvery { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// After that, an event whose message still can't be sent is set aside, until somebody has looked at it. Whether Kafka takes an
    /// event has no such limit.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "7.00:00:00")]
    public TimeSpan GiveUpAfter { get; init; } = TimeSpan.FromDays(1);

    /// <summary>How long what was set aside waits for somebody.</summary>
    [Range(typeof(TimeSpan), "7.00:00:00", "365.00:00:00")]
    public TimeSpan KeepSetAsideFor { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Stands before each name in Kafka, so that several Payzos can share one, as the tests do.</summary>
    public string? Prefix { get; init; }

    /// <summary>CAP tries three times at once, and then again and again.</summary>
    public int MostTries => 3 + (int)Math.Ceiling(GiveUpAfter / TryAgainEvery);
}
