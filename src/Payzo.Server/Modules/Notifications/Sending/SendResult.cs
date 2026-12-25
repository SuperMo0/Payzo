namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>What became of one try to send something, to a phone or by email.</summary>
internal enum SendOutcome
{
    /// <summary>Whoever carries it took it.</summary>
    Taken,

    /// <summary>Nobody gets anything there any more: somebody deleted the app, or there is no such mailbox. It never will under this address.</summary>
    Gone,

    /// <summary>They don't want this message, and won't want it later either. The next one may well get there.</summary>
    Refused,

    /// <summary>It can work in a while.</summary>
    Failed,

    /// <summary>Nobody should get it any more, for example because the person has signed out there. Nothing was sent.</summary>
    NotWanted,
}

/// <param name="Why">What went wrong, without anything about a person: a status or the kind of an exception, and never their text.</param>
/// <param name="Wait">How long to leave them alone, if they said so.</param>
internal sealed record SendResult(SendOutcome Outcome, string? Why = null, TimeSpan? Wait = null);
