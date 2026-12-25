using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications;

/// <summary>What the app reacts to. It has the words for people.</summary>
internal static class NotificationProblems
{
    /// <summary>The browser gets its notifications from somebody whom Payzo doesn't know, so it can't send any there.</summary>
    public static IResult UnknownService => Problems.Problem("unknown-push-service", "Payzo can't send notifications to this browser.");

    /// <summary>The app has to take the new key and switch notifications on once more.</summary>
    public static IResult KeyChanged => Problems.Problem("push-key-changed", "This was made for a key that Payzo doesn't use any more.", StatusCodes.Status409Conflict);

    /// <summary>It isn't exactly one address, or its part before the @ isn't ASCII.</summary>
    public static IResult InvalidEmail => Problems.Problem("invalid-email", "This is not an email address that Payzo can write to.");

    /// <summary>This person asked for a code less than a minute ago, or often enough today. It says nothing about others who use the same address.</summary>
    public static IResult TooManyEmailCodes(HttpContext context, TimeSpan wait) => Problems.TooMany(context, "too-many-email-codes", "This person asked for too many codes by email.", wait);

    /// <summary>It was confirmed already, was taken away, or a day has passed.</summary>
    public static IResult NoNewEmail => Problems.Problem("no-new-email", "No email address waits for a code.", StatusCodes.Status409Conflict);

    public static IResult NoEmail => Problems.Problem("no-email", "There is no confirmed email address.", StatusCodes.Status409Conflict);

    /// <summary>The same two as for signing in.</summary>
    public static IResult WrongCode => Problems.Problem("wrong-code", "The code is wrong.");

    public static IResult UnusableCode => Problems.Problem("unusable-code", "The code is too old, was guessed at too often, or never went out. Ask for a new one.");
}
