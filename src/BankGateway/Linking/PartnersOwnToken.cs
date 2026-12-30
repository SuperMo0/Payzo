using System.Security.Claims;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace BankGateway.Linking;

/// <summary>
/// Gives a partner a token that stands for itself and for no person. Each opens one of two addresses. With the one, the partner asks how its own payments
/// stand, also after the payer has ended the link. With the other, it asks whose account a number is, also for a payer who has no account here. In both
/// cases, no person's token would do. Like all others, it is bound to the partner's certificate (RFC 8705), and lasts as long as they do.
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
        if (context.Request.GetScopes() is not [(PartnerPermissions.PaymentStatus or PartnerPermissions.AccountName) and var permission])
        {
            context.Reject(Errors.InvalidScope, $"Without a person, a partner can ask only for \"{PartnerPermissions.PaymentStatus}\" or \"{PartnerPermissions.AccountName}\", one at a time.");
            return ValueTask.CompletedTask;
        }

        var identity = new ClaimsIdentity("bank-gateway", Claims.Name, Claims.Role).SetClaim(Claims.Subject, context.Request.ClientId);
        identity.SetScopes(permission);
        identity.SetResources(GatewayExtensions.Audience);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        context.SignIn(new ClaimsPrincipal(identity));
        return ValueTask.CompletedTask;
    }
}
