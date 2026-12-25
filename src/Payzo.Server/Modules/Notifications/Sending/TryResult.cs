namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>What became of one try to send something, to a phone or by email.</summary>
internal enum TryOutcome
{
    /// <summary>Whoever carries it took it.</summary>
    Taken,

    /// <summary>Nobody gets anything there any more: somebody deleted the app, or there is no such mailbox. It never will under this address.</summary>
    Gone,

    /// <summary>They don't want this message, and won't want it later either. The next one may well get there.</summary>
    Refused,

    /// <summary>It can work in a while.</summary>
    Failed,

    /// <summary>
    /// They have all of it, and their answer got lost. So nobody knows whether it goes on from there. It is tried again a few times, and each of these
    /// counts as sent.
    /// </summary>
    Unanswered,

    /// <summary>Nobody should get it any more, for example because the person has signed out there. Nothing was sent.</summary>
    NotWanted,

    /// <summary>
    /// So many have gone there today that this one doesn't, and nothing was sent. Of a code nobody hears this: others may have asked for the same
    /// address, and that is nobody's business.
    /// </summary>
    TooMany,
}

/// <param name="Why">What went wrong, without anything about a person: a status or the kind of an exception, and never their text.</param>
/// <param name="Wait">How long to leave them alone, if they said so.</param>
internal sealed record TryResult(TryOutcome Outcome, string? Why = null, TimeSpan? Wait = null);
