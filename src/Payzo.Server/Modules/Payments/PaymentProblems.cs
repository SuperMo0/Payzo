using Microsoft.AspNetCore.Http.HttpResults;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments;

/// <summary>Why somebody can't pay, or can't pay this person. The app says for each what to do next.</summary>
internal static class PaymentProblems
{
    public static ProblemHttpResult InvalidPhone =>
        Problems.Problem("invalid-phone", "This is not a mobile number that can have an account.");

    public static ProblemHttpResult OwnNumber => Problems.Problem("own-number", "This is the person's own number.");

    public static ProblemHttpResult NoLinkedAccount =>
        Problems.Problem("no-linked-account", "The person has to link a bank account first.", StatusCodes.Status409Conflict);

    /// <summary>
    /// The same for somebody who has signed up and not linked a bank. They can't get money, and it is nobody's business that
    /// they are here.
    /// </summary>
    public static ProblemHttpResult NotOnPayzo =>
        Problems.Problem("not-on-payzo", "Nobody with this number can get money by Payzo yet.", StatusCodes.Status404NotFound);

    public static ProblemHttpResult TooManyPeople(HttpContext context, TimeSpan wait) =>
        Problems.TooMany(context, "too-many-people", "The person looked up too many people today.", wait);
}
