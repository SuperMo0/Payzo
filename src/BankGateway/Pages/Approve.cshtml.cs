using System.Security.Claims;
using BankGateway.CoreSystem;
using BankGateway.Linking;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Pages;

/// <summary>
/// The page where a person sees what the partner will be able to do, and agrees or doesn't. Before that, they sign in and
/// choose an account on the bank's own page. A sign-in from before the partner asked doesn't count, because somebody else
/// may hold the phone now.
/// </summary>
internal sealed class ApproveModel(LinkRequests requests, SignInScheme signIn) : PageModel
{
    private LinkRequest? _link;
    private string? _reference;
    private Person? _person;

    public LinkRequest Link => _link ??= requests.Current(HttpContext);

    public Person Person => _person!;

    /// <summary>What the form has to send along, so that the answer belongs to the same request.</summary>
    public OpenIddictRequest Asked => HttpContext.GetOpenIddictServerRequest()!;

    private ICoreSystem CoreSystem => HttpContext.RequestServices.GetRequiredKeyedService<ICoreSystem>(Link.Bank.Id);

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken) => await FindPersonAsync(cancellationToken) ? Page() : SignInFirst();

    public async Task<IActionResult> OnPostAgreeAsync(CancellationToken cancellationToken)
    {
        if (!await FindPersonAsync(cancellationToken))
        {
            return SignInFirst();
        }

        var identity = LinkAtBank.ToIdentity(Link.Bank, _reference!, Person);
        identity.SetScopes(Asked.GetScopes());
        identity.SetResources(GatewayExtensions.Audience);
        identity.SetDestinations(claim => claim.Type == Claims.Subject ? [Destinations.AccessToken, Destinations.IdentityToken] : [Destinations.AccessToken]);
        await HttpContext.SignOutAsync(signIn.Name);
        return SignIn(new ClaimsPrincipal(identity), OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>The partner learns that the person didn't want to, and nothing else.</summary>
    public async Task<IActionResult> OnPostCancelAsync(CancellationToken cancellationToken)
    {
        if (await FindPersonAsync(cancellationToken))
        {
            await CoreSystem.EndLinkAsync(_reference!, cancellationToken);
        }

        await HttpContext.SignOutAsync(signIn.Name);
        return Forbid(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private async Task<bool> FindPersonAsync(CancellationToken cancellationToken)
    {
        var signedIn = await HttpContext.AuthenticateAsync(signIn.Name);
        if (signedIn is not { Succeeded: true, Properties.IssuedUtc: { } since } || since < Link.AskedAt)
        {
            return false;
        }

        _reference = signedIn.Principal.GetClaim(SignInRequest.LinkClaim)
            ?? throw new InvalidOperationException($"The bank's sign-in has to say in the claim \"{SignInRequest.LinkClaim}\" which link the customer made.");
        _person = await CoreSystem.FindPersonAsync(_reference, cancellationToken);
        return _person is not null;
    }

    private ChallengeResult SignInFirst() => Challenge(
        new SignInRequest(Link.Bank.Id, Link.PhoneNumber).ToProperties(
            returnTo: $"{Request.PathBase}{Request.Path}{QueryString.Empty.Add(Parameters.ClientId, Asked.ClientId!).Add(Parameters.RequestUri, Asked.RequestUri!)}"),
        signIn.Name);
}
