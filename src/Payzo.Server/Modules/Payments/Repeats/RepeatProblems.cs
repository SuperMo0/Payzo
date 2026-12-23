using Microsoft.AspNetCore.Http.HttpResults;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments.Repeats;

/// <summary>What can be wrong with an <c>Idempotency-Key</c>. The draft names a status for each.</summary>
internal static class RepeatProblems
{
    public static ProblemHttpResult NoKey =>
        Problems.Problem("idempotency-key-missing", $"This request needs the header {Turns.Header}, with a UUID in quotes.");

    /// <summary>The first one will end in a moment. The app asks again then.</summary>
    public static ProblemHttpResult StillRunning =>
        Problems.Problem("request-running", "The first request with this key is still running.", StatusCodes.Status409Conflict);

    public static ProblemHttpResult OtherContent =>
        Problems.Problem("idempotency-key-used", "This key was used before for something else.", StatusCodes.Status422UnprocessableEntity);
}
