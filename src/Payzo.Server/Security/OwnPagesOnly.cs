using Microsoft.AspNetCore.Antiforgery;
using Payzo.Server.Operations;

namespace Payzo.Server.Security;

internal static class OwnPagesOnly
{
    /// <summary>
    /// Refuses requests that a browser sends from another site. Endpoints that read a cookie need this, because
    /// the browser adds the cookie by itself. .NET makes the decision, from the <c>Sec-Fetch-Site</c> and
    /// <c>Origin</c> headers that no page can change, but enforces it only for forms.
    /// </summary>
    public static TBuilder AcceptOnlyOwnPages<TBuilder>(this TBuilder endpoints)
        where TBuilder : IEndpointConventionBuilder =>
        endpoints.AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext;
            var verdict = await request.RequestServices.GetRequiredService<ICsrfProtection>().ValidateAsync(request);
            return verdict.IsAllowed ? await next(context) : Problems.FromAnotherSite;
        }).ProducesProblem(StatusCodes.Status403Forbidden);
}
