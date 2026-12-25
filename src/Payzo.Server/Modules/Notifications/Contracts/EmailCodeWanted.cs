using Payzo.Server.Events;

namespace Payzo.Server.Modules.Notifications.Contracts;

/// <summary>
/// Somebody has typed an email address, or wants another code there. It is saved together with the address. The worker makes the code when it
/// sends it, so nothing that waits has a code in it.
/// </summary>
/// <param name="CustomerId">Who it was. The worker can only see the rows of one customer at a time, so it has to know which one.</param>
/// <param name="CodeId">Which code. Never the address: whoever reads Kafka learns only that somebody adds one.</param>
internal sealed record EmailCodeWanted(Guid CustomerId, Guid CodeId) : IEvent
{
    public const string Name = "notifications.email-code-wanted";

    static string IEvent.Topic => Name;
}
