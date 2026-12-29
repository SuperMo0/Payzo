using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>The phone this request came from, and whether it is locked. <see cref="SessionStore"/> finds out.</summary>
internal sealed class CurrentSession : ICurrentPhone
{
    private Session? _session;

    /// <summary>Behind an endpoint for signed-in people there is always one.</summary>
    public Guid Id => Known.Id;

    public string KeyHash => Known.KeyHash;

    /// <summary>Whether Face ID is turned on for this phone.</summary>
    public bool HasPasskey => PasskeyId is not null;

    /// <summary>Our own id of the passkey that this phone uses.</summary>
    public Guid? PasskeyId => _session?.PasskeyId;

    /// <summary>Whether five wrong PINs were typed on this phone since it signed in.</summary>
    public bool HasUsedUpPins => _session?.PinsUsedUpAt is not null;

    /// <summary>
    /// Whether nothing on this phone approves a payment before it signs in again: its PIN has no tries left, and Face ID is turned off
    /// (docs/adr/0003-signing-in.md, rule 5).
    /// </summary>
    public bool HasNothingToPayWith => HasUsedUpPins && !HasPasskey && IsLocked;

    /// <summary>Whether the person has to unlock first. Also true if nobody asked yet.</summary>
    public bool IsLocked { get; private set; } = true;

    private Session Known => _session ?? throw new InvalidOperationException("Nobody is signed in.");

    public void Set(Session session, bool isLocked) => (_session, IsLocked) = (session, isLocked);
}
