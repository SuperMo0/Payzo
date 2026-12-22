using Microsoft.AspNetCore.Http.HttpResults;
using static Payzo.Server.Operations.Problems;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>What can go wrong while signing in, for the app to explain.</summary>
internal static class SignInProblems
{
    public static ProblemHttpResult InvalidPhone { get; } =
        Problem("invalid-phone", "This is not a mobile number that can have an account.");

    /// <summary>Too late, already done in another tab, or skipped. <c>GET /sign-in</c> says which step it is.</summary>
    public static ProblemHttpResult WrongStep { get; } =
        Problem("wrong-step", "The sign-in is not at this step.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult WrongCode { get; } = Problem("wrong-code", "The code is wrong.");

    public static ProblemHttpResult UnusableCode { get; } =
        Problem("unusable-code", "The code is too old, was used, or was guessed at too often. Ask for a new one.");

    public static ProblemHttpResult AdultsOnly { get; } = Problem("adults-only", "An account is for people of 18 or older.");

    public static ProblemHttpResult ObviousPin { get; } = Problem("obvious-pin", "This PIN is too easy to guess.");

    public static ProblemHttpResult WrongPin { get; } = Problem("wrong-pin", "The PIN is wrong.");

    public static ProblemHttpResult TooManyCodes(HttpContext context, TimeSpan wait) =>
        TooMany(context, "too-many-codes", "This number got too many codes.", wait);

    public static ProblemHttpResult TooManyPins(HttpContext context, TimeSpan wait) =>
        TooMany(context, "too-many-pins", "The PIN was wrong too often.", wait);
}
