namespace Payzo.Server.Events;

/// <summary>
/// Something that has happened, for whoever wants to know. It goes through Kafka and is kept for days, so it holds ids and
/// nothing about a person: whoever hears of it reads the rest from the database (docs/adr/0011-events-and-messages.md).
/// </summary>
internal interface IEvent
{
    /// <summary>What Kafka calls this kind of event. It never changes, because older versions and kept events have it too.</summary>
    static abstract string Topic { get; }
}
