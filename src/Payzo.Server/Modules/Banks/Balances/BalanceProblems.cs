using Microsoft.AspNetCore.Http.HttpResults;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Balances;

/// <summary>Why there is no balance. The app says for each what that means.</summary>
internal static class BalanceProblems
{
    /// <summary>The same for an account of somebody else, so nobody learns which there are.</summary>
    public static ProblemHttpResult UnknownAccount =>
        Problems.Problem("unknown-account", "The person has no such account.", StatusCodes.Status404NotFound);

    public static ProblemHttpResult NotShown => Problems.Problem("balance-not-shown", "This bank doesn't show balances.");

    /// <summary>After a year, or because somebody ended it at the bank.</summary>
    public static ProblemHttpResult LinkEnded =>
        Problems.Problem("link-ended", "The bank's permission has ended. The person can link the account again.", StatusCodes.Status409Conflict);

    /// <summary>The bank isn't silent, so the app doesn't say so. It says only that there is no balance to show.</summary>
    public static ProblemHttpResult Unclear =>
        Problems.Problem("balance-unclear", "The bank refused, or gave an answer that doesn't count.", StatusCodes.Status424FailedDependency);

    public static ProblemHttpResult TooMany(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-balances", "The balance was asked for too often.", wait);
}
