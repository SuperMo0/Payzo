using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// Sets up ASP.NET Core's cookie for the API. It lasts as long as a session can, and <see cref="SessionStore"/> alone
/// decides whether the session still counts.
/// </summary>
internal sealed class SessionCookie(SessionStore store, IOptions<SessionLifetimes> lifetimes)
    : IConfigureNamedOptions<CookieAuthenticationOptions>
{
    public void Configure(string? name, CookieAuthenticationOptions options)
    {
        options.Cookie = HostCookies.Named("payzo-session");
        options.SessionStore = store;
        options.ExpireTimeSpan = lifetimes.Value.Longest;
        options.SlidingExpiration = false;

        options.Events.OnSigningIn = context =>
        {
            context.Properties.IsPersistent = true; // also after the browser was closed
            return Task.CompletedTask;
        };
        // The API answers with a status. By default, ASP.NET Core would send people to a page of the server.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            // RFC 9110 (11.6.1) wants a scheme named here, and there is none for cookies in its registry.
            context.Response.Headers[HeaderNames.WWWAuthenticate] = "Cookie";
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    public void Configure(CookieAuthenticationOptions options) => Configure(name: null, options);
}

internal static class SessionExtensions
{
    /// <summary>Identity's cookie, with <see cref="SessionStore"/> behind it, and the lock for every module's endpoints.</summary>
    public static void AddSessions(this IServiceCollection services)
    {
        services.AddSingleton<SessionStore>();
        services.AddSingleton<SessionLock>();
        services.AddScoped<CurrentSession>();
        services.AddScoped<ICurrentPhone>(provider => provider.GetRequiredService<CurrentSession>());
        services.AddScoped<ISignedInPhones, SignedInPhones>();
        services.AddScoped<IAuthorizationHandler, IsUnlockedHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, LockedAnswer>();
        services.AddAuthorizationBuilder().SetDefaultPolicy(
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new IsUnlocked()).Build());
        services.AddSingleton<IConfigureOptions<CookieAuthenticationOptions>, SessionCookie>();
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme);
    }
}
