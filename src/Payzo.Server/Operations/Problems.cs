using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace Payzo.Server.Operations;

/// <summary>
/// The errors that the app reacts to, each with its own <c>type</c> that never changes. The app has the
/// words for people; a title is for whoever reads the API's answers.
/// </summary>
internal static class Problems
{
    public static ProblemHttpResult FromAnotherSite { get; } =
        Problem("from-another-site", "This request came from another site.", StatusCodes.Status403Forbidden);

    public static ProblemHttpResult Problem(string type, string title, int status = StatusCodes.Status400BadRequest) =>
        TypedResults.Problem(type: $"urn:payzo:problem:{type}", title: title, statusCode: status);

    /// <summary>Too many tries. The <c>Retry-After</c> header says in how many seconds the next one counts.</summary>
    public static ProblemHttpResult TooMany(HttpContext context, string type, string title, TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);
        context.Response.Headers[HeaderNames.RetryAfter] = seconds.ToString(CultureInfo.InvariantCulture);
        return Problem(type, title, StatusCodes.Status429TooManyRequests);
    }
}
