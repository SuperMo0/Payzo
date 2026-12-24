using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications;

/// <summary>What the app reacts to. It has the words for people.</summary>
internal static class NotificationProblems
{
    /// <summary>The browser gets its notifications from somebody whom Payzo doesn't know, so it can't send any there.</summary>
    public static IResult UnknownService => Problems.Problem("unknown-push-service", "Payzo can't send notifications to this browser.");

    /// <summary>The app has to take the new key and switch notifications on once more.</summary>
    public static IResult KeyChanged => Problems.Problem("push-key-changed", "This was made for a key that Payzo doesn't use any more.", StatusCodes.Status409Conflict);
}
