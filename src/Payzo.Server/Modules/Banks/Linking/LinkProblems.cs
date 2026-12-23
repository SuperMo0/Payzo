using Microsoft.AspNetCore.Http.HttpResults;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>Why a link didn't work, or can't be changed. The app says for each what to do next.</summary>
internal static class LinkProblems
{
    /// <summary>
    /// 424 says that something else had to work first. The app takes 502 to 504 for a server of Payzo that is down.
    /// </summary>
    public static ProblemHttpResult BankSilent =>
        Problems.Problem("bank-silent", "The bank doesn't answer.", StatusCodes.Status424FailedDependency);

    public static ProblemHttpResult UnknownBank => Problems.Problem("unknown-bank", "Payzo doesn't reach this bank.");

    public static ProblemHttpResult Cancelled => Problems.Problem("link-cancelled", "The person didn't agree at the bank.");

    /// <summary>It says no more than this, because it may be somebody trying another person's link.</summary>
    public static ProblemHttpResult NotThisLink => Problems.Problem("link-over", "This link belongs to somebody else, was used before, or is too old.");

    public static ProblemHttpResult Refused => Problems.Problem("link-refused", "The bank refused, or gave an answer that makes no sense.");

    public static ProblemHttpResult OtherPhone => Problems.Problem("other-phone", "The bank knows this person by another phone number.");

    public static ProblemHttpResult TooYoung => Problems.Problem("too-young", "The person is younger than 18.");

    public static ProblemHttpResult AlreadyOnPayzo =>
        Problems.Problem("already-on-payzo", "This person at the bank already has a Payzo account.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult AnotherPerson =>
        Problems.Problem("another-person", "This Payzo account belongs to somebody else at the bank.", StatusCodes.Status409Conflict);

    /// <summary>The same for an account of somebody else, so nobody learns which there are.</summary>
    public static ProblemHttpResult UnknownAccount =>
        Problems.Problem("unknown-account", "The person has no such account.", StatusCodes.Status404NotFound);

    /// <summary>Its bank is linked, and Payzo sends no money there: the connection hasn't shown that this is safe, or somebody has stopped it.</summary>
    public static ProblemHttpResult CannotReceive =>
        Problems.Problem("account-cannot-receive", "Payzo can't send money to this account now. Choose one at another bank.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult ChooseReceivingAccount =>
        Problems.Problem("choose-receiving-account", "This is the account where money should arrive. Say in which other one it does from now on.", StatusCodes.Status409Conflict);

    /// <summary>Payzo still needs the permission for it.</summary>
    public static ProblemHttpResult PaymentUnderway => Problems.Problem(
        "payment-underway", "A payment from this account is still on its way. The account can be removed when it has arrived or was refused.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult TooManyLinks(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-links", "Too many links were started.", wait);

    public static ProblemHttpResult Of(Connections.BankProblem problem) => problem switch
    {
        Connections.BankProblem.NoAnswer => BankSilent,
        Connections.BankProblem.Cancelled => Cancelled,
        Connections.BankProblem.NotThisLink => NotThisLink,
        _ => Refused,
    };
}
