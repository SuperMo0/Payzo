using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

internal static class SignOut
{
    public static void MapSignOut(this IEndpointRouteBuilder api) =>
        api.MapDelete("/session", async (HttpContext context, CustomerSessions sessions, CancellationToken cancellationToken) =>
            {
                if (context.Request.Cookies[CustomerSessions.Cookie] is { Length: > 0 } cookie)
                {
                    await sessions.EndAsync(cookie, cancellationToken);
                    HostCookies.Delete(context.Response, CustomerSessions.Cookie);
                }

                return TypedResults.NoContent();
            })
            .WithName("signOut")
            .WithTags("Accounts")
            .WithSummary("Signs this phone out.");
}
