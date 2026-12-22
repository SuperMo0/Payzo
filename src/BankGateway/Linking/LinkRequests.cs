using System.Collections.Immutable;
using BankGateway.Settings;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace BankGateway.Linking;

/// <summary>What a partner asks of the person in front of the screen.</summary>
/// <param name="PhoneNumber">The number that the partner knows. It helps the bank's sign-in, and proves nothing by itself.</param>
/// <param name="Permissions">Each a <see cref="LinkPermissions"/>.</param>
/// <param name="AskedAt">When the partner's server sent it, to the second.</param>
internal sealed record LinkRequest(
    BankSettings Bank, PartnerSettings Partner, string? PhoneNumber, ImmutableArray<string> Permissions, DateTimeOffset AskedAt);

/// <summary>
/// Reads the request that a partner's server pushed before it sent the person here. The address in the browser has only
/// a random reference to it, and OpenIddict has already checked everything about it.
/// </summary>
internal sealed class LinkRequests(IOptions<GatewaySettings> settings)
{
    /// <summary>Says which bank, where one gateway serves several.</summary>
    public const string BankParameter = "bank";

    /// <exception cref="InvalidOperationException">This address isn't one where a link begins.</exception>
    public LinkRequest Current(HttpContext context)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("There is no request to link an account.");
        var pushed = context.Features.Get<OpenIddictServerAspNetCoreFeature>()?.Transaction?
            .GetProperty<ValidateAuthorizationRequestContext>(typeof(ValidateAuthorizationRequestContext).FullName!)?.RequestTokenPrincipal;
        var askedAt = pushed?.GetCreationDate() ?? throw new InvalidOperationException("The request to link an account wasn't pushed.");
        return new(
            settings.Value.FindBank((string?)request[BankParameter])!, // CheckPushedRequest has looked
            settings.Value.FindPartner(request.ClientId),
            request.LoginHint,
            [.. request.GetScopes().Intersect([LinkPermissions.Account, LinkPermissions.Payments, LinkPermissions.Fees])],
            askedAt.AddTicks(-(askedAt.Ticks % TimeSpan.TicksPerSecond)));
    }

    /// <summary>The language that the partner's app is in. A cookie keeps it for the bank's own pages.</summary>
    public static Task<ProviderCultureResult?> LanguageAsync(HttpContext context)
    {
        if (context.GetOpenIddictServerRequest()?.UiLocales is not { Length: > 0 } language)
        {
            return Task.FromResult<ProviderCultureResult?>(null);
        }

        context.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("", language)),
            new() { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = true });
        return Task.FromResult<ProviderCultureResult?>(new(language));
    }
}
