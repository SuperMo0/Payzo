using Payzo.Server.Operations;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <param name="Session">Empty when nobody is signed in on this phone.</param>
internal sealed record RenewSessionResponse(SessionResponse? Session);

internal static class RenewSession
{
    public static void MapRenewSession(this IEndpointRouteBuilder api) =>
        api.MapPost("/session", async (HttpContext context, CustomerSessions sessions, CancellationToken cancellationToken) =>
            {
                if (context.Request.Cookies[CustomerSessions.Cookie] is not { Length: > 0 } cookie)
                {
                    return Results.Ok(new RenewSessionResponse(Session: null));
                }

                if (await sessions.RenewAsync(cookie, cancellationToken) is { } token)
                {
                    return Results.Ok(new RenewSessionResponse(sessions.Answer(context.Response, token)));
                }

                HostCookies.Delete(context.Response, CustomerSessions.Cookie);
                return Problems.Problem("signed-out", "This phone was signed out.", StatusCodes.Status401Unauthorized);
            })
            .Produces<RenewSessionResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("renewSession")
            .WithTags("Accounts")
            .WithSummary("Gives a phone that is signed in its next access token.");
}
