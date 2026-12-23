using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Payzo.Server.Modules.Accounts.Codes;
using static Payzo.Server.Operations.Problems;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>What can go wrong while signing in, for the app to explain.</summary>
internal static class SignInProblems
{
    public static ProblemHttpResult InvalidPhone =>
        Problem("invalid-phone", "This is not a mobile number that can have an account.");

    /// <summary>Too late, already done in another tab, or skipped. <c>GET /sign-in</c> says which step it is.</summary>
    public static ProblemHttpResult WrongStep =>
        Problem("wrong-step", "The sign-in is not at this step.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult WrongCode => Problem("wrong-code", "The code is wrong.");

    public static ProblemHttpResult UnusableCode =>
        Problem("unusable-code", "The code is too old, was used, or was guessed at too often. Ask for a new one.");

    public static ProblemHttpResult AdultsOnly => Problem("adults-only", "An account is for people of 18 or older.");

    public static ProblemHttpResult ObviousPin => Problem("obvious-pin", "This PIN is too easy to guess.");

    /// <param name="triesLeft">In the answer it is <c>triesLeft</c>: how many more there are before the PIN has to wait.</param>
    public static ProblemHttpResult WrongPin(int triesLeft) => Problem("wrong-pin", "The PIN is wrong.", more: ("triesLeft", triesLeft));

    /// <summary>Why no code was sent. None of these says whether the number has an account.</summary>
    public static ProblemHttpResult Of(NoCode refused, HttpContext context) => refused.Reason switch
    {
        CodeRefusal.TooManyForNumber =>
            TooMany(context, "too-many-codes", "This number got too many codes.", refused.Wait!.Value),
        CodeRefusal.TooManyWrongCodes =>
            TooMany(context, "too-many-wrong-codes", "Too many wrong codes were typed for this number.", refused.Wait!.Value),
        CodeRefusal.TooManyFromHere =>
            TooMany(context, "too-many-codes-from-here", "This phone or its network asked for too many codes.", refused.Wait!.Value),
        CodeRefusal.WrongReceivedCode =>
            Problem("wrong-received-code", "No message with this code went to this number."),
        CodeRefusal.Unreachable =>
            Problem("number-without-telegram", "This number can't get codes in Telegram."),
        CodeRefusal.NotSent =>
            Problem("code-not-sent", "The code couldn't be sent. Try again.", StatusCodes.Status503ServiceUnavailable),
        CodeRefusal.Paused =>
            TooMany(context, "sign-up-paused", "No more codes are sent today.", refused.Wait!.Value, StatusCodes.Status503ServiceUnavailable),
        CodeRefusal.BotCheck =>
            Problem("bot-check-failed", "The solution of the bot check is wrong, too old, or was used before."),
        _ => throw new UnreachableException(),
    };

    public static ProblemHttpResult TooManyPins(HttpContext context, TimeSpan wait) =>
        TooMany(context, "too-many-pins", "There were too many tries with a PIN.", wait);
}
