using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;

namespace Payzo.Server.Operations;

/// <summary>
/// The errors that the app reacts to, each with its own <c>type</c> that never changes. The app has the
/// words for people; a title is for whoever reads the API's answers.
/// </summary>
/// <remarks>Each answer needs an object of its own, because ASP.NET Core writes the request's trace id into it.</remarks>
internal static class Problems
{
    /// <summary>
    /// The type is an address without a domain, so it is the same everywhere (RFC 9457, section 3.1.1). The app knows
    /// it too: <c>refusalOf</c> in <c>problem-of.ts</c>.
    /// </summary>
    private const string Types = "/problems/";

    public static ProblemHttpResult FromAnotherSite =>
        Problem("from-another-site", "This request came from another site.", StatusCodes.Status403Forbidden);

    /// <param name="more">Something that the app has to know too (RFC 9457, section 3.2).</param>
    public static ProblemHttpResult Problem(string type, string title, int status = StatusCodes.Status400BadRequest, params (string Name, object Value)[] more) =>
        TypedResults.Problem(type: Types + type, title: title, statusCode: status, extensions: more.Select(one => KeyValuePair.Create(one.Name, (object?)one.Value)));

    /// <summary>Too many tries. The <c>Retry-After</c> header says in how many seconds the next one counts.</summary>
    public static ProblemHttpResult TooMany(
        HttpContext context, string type, string title, TimeSpan wait, int status = StatusCodes.Status429TooManyRequests)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);
        context.Response.Headers[HeaderNames.RetryAfter] = seconds.ToString(CultureInfo.InvariantCulture);
        return Problem(type, title, status);
    }
}
