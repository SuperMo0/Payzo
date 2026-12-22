using System.Security.Claims;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <param name="IsSignedIn">Whether this phone has a session that still counts.</param>
/// <param name="IsTestMoney">Whether every lira in the app is only for trying things out. Each screen says so then.</param>
internal sealed record SessionResponse(bool IsSignedIn, bool IsTestMoney);

/// <summary>For an endpoint that is open to everybody and still wants to know who is signed in.</summary>
internal sealed class AsksWhoIsSignedIn;

internal static class GetSession
{
    /// <summary>Every first visit asks this, so "nobody" is an answer like any other and not an error.</summary>
    public static void MapGetSession(this IEndpointRouteBuilder api) =>
        api.MapGet("/session", (ClaimsPrincipal user, IMoney money) =>
                new SessionResponse(user.Identity?.IsAuthenticated is true, money.IsTest))
            .AllowAnonymous()
            .WithMetadata(new AsksWhoIsSignedIn())
            .WithName("getSession")
            .WithTags("Accounts")
            .WithSummary("Says whether somebody is signed in on this phone, and whether the money is real.");
}
