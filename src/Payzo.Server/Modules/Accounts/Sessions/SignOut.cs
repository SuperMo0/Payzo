using Microsoft.AspNetCore.Authentication;

namespace Payzo.Server.Modules.Accounts.Sessions;

internal static class SignOut
{
    public static void MapSignOut(this IEndpointRouteBuilder api) =>
        api.MapDelete("/session", async (HttpContext context) =>
            {
                await context.SignOutAsync();
                return TypedResults.NoContent();
            })
            .WithMetadata(new WorksWhileLocked())
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("signOut")
            .WithTags("Accounts")
            .WithSummary("Signs this phone out.");
}
