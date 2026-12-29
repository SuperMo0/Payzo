using System.Security.Claims;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace BankGateway.Linking;

/// <summary>
/// Gives a partner a token that stands for itself and for no person. It opens one of two things: asking how the partner's own
/// payments stand, or asking whose account a number is. A payment has to stay answerable after the person has ended the link, and then no token of
/// theirs is left. And whose account it is, somebody asks who may have none here. The token is bound to the partner's certificate, like all others
/// (RFC 8705), and lasts as long as they do.
/// </summary>
internal sealed class PartnersOwnToken : IOpenIddictServerHandler<HandleTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleTokenRequestContext>()
            .UseSingletonHandler<PartnersOwnToken>()
            .SetOrder(int.MinValue + 100_000)
            .Build();

    public ValueTask HandleAsync(HandleTokenRequestContext context)
    {
        if (!context.Request.IsClientCredentialsGrantType())
        {
            return ValueTask.CompletedTask;
        }

        // OpenIddict has checked who the partner is. Everything else in this list needs a person who agrees.
        if (context.Request.GetScopes() is not [(PartnerPermissions.PaymentStatus or PartnerPermissions.AccountName), ..])
        {
            context.Reject(Errors.InvalidScope, $"Without a person, a partner can ask only for \"{PartnerPermissions.PaymentStatus}\" or \"{PartnerPermissions.AccountName}\", one at a time.");
            return ValueTask.CompletedTask;
        }

        var identity = new ClaimsIdentity("bank-gateway", Claims.Name, Claims.Role).SetClaim(Claims.Subject, context.Request.ClientId);
        identity.SetScopes(context.Request.GetScopes());
        identity.SetResources(GatewayExtensions.Audience);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        context.SignIn(new ClaimsPrincipal(identity));
        return ValueTask.CompletedTask;
    }
}
