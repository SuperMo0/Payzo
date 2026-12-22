using BankGateway.Settings;
using Microsoft.AspNetCore;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers;

namespace BankGateway.Linking;

/// <summary>
/// When a partner gives a token back, the link behind it ends in the bank's own system too. From then on, no other token
/// of the same link is worth anything either.
/// </summary>
internal sealed class EndLinkWithToken(IOptions<GatewaySettings> settings) : IOpenIddictServerHandler<HandleRevocationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleRevocationRequestContext>()
            .UseSingletonHandler<EndLinkWithToken>()
            .SetOrder(Revocation.RevokeToken.Descriptor.Order - 500)
            .Build();

    public async ValueTask HandleAsync(HandleRevocationRequestContext context)
    {
        if (!LinkAtBank.IsIn(context.GenericTokenPrincipal))
        {
            return; // the partner's own token (PartnersOwnToken), which stands for no person
        }

        var at = LinkAtBank.Of(context.GenericTokenPrincipal, settings.Value);
        await at.CoreSystem(context.Transaction.GetHttpRequest()!.HttpContext.RequestServices).EndLinkAsync(at.Link, context.CancellationToken);
    }
}
