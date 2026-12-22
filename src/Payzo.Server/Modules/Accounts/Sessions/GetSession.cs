using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <param name="IsSignedIn">Whether this phone has a session that still counts.</param>
/// <param name="IsLocked">Whether the person has to unlock before anything else answers. Only for somebody who is signed in.</param>
/// <param name="HasPasskey">Whether Face ID or a fingerprint is turned on for this phone.</param>
/// <param name="IsTestMoney">Whether every lira in the app is only for trying things out. Each screen says so then.</param>
internal sealed record SessionResponse(bool IsSignedIn, bool IsLocked, bool HasPasskey, bool IsTestMoney);

/// <summary>For an endpoint that is open to everybody and still wants to know who is signed in.</summary>
internal sealed class AsksWhoIsSignedIn;

internal static class GetSession
{
    /// <summary>Every first visit asks this, so "nobody" is an answer like any other and not an error.</summary>
    public static void MapGetSession(this IEndpointRouteBuilder api) =>
        api.MapGet("/session", (HttpContext context, CurrentSession session, IMoney money) =>
                context.User.Identity?.IsAuthenticated is true
                    ? new SessionResponse(IsSignedIn: true, session.IsLocked, session.HasPasskey, money.IsTest)
                    : new SessionResponse(IsSignedIn: false, IsLocked: false, HasPasskey: false, money.IsTest))
            .AllowAnonymous()
            .WithMetadata(new AsksWhoIsSignedIn())
            .WithName("getSession")
            .WithTags("Accounts")
            .WithSummary("Says whether somebody is signed in on this phone, whether it is locked, and whether the money is real.");
}
