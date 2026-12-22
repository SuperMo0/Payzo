using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers;

namespace BankGateway.Linking;

/// <summary>
/// A link has one refresh token, for as long as it lasts. OpenIddict gives out another one at every use, also when it
/// leaves the first as it is, and has no setting for that. Partners look at balances many times a day, so each link would
/// get hundreds of rows that stay for a year.
/// </summary>
internal sealed class OneTokenForALink : IOpenIddictServerHandler<ProcessSignInContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ProcessSignInContext>()
            .UseSingletonHandler<OneTokenForALink>()
            .SetOrder(EvaluateGeneratedTokens.Descriptor.Order + 500)
            .Build();

    public ValueTask HandleAsync(ProcessSignInContext context)
    {
        if (context.EndpointType == OpenIddictServerEndpointType.Token && context.Request.IsRefreshTokenGrantType())
        {
            context.GenerateRefreshToken = context.IncludeRefreshToken = false;
        }

        return ValueTask.CompletedTask;
    }
}
