using BankGateway.Settings;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace BankGateway.Linking;

/// <summary>Refuses a bank that isn't here while the partner's server is still listening, and not later in front of the person.</summary>
internal sealed class CheckPushedRequest(IOptions<GatewaySettings> settings) : IOpenIddictServerHandler<ValidatePushedAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidatePushedAuthorizationRequestContext>()
            .UseSingletonHandler<CheckPushedRequest>()
            .SetOrder(int.MaxValue - 100_000)
            .Build();

    public ValueTask HandleAsync(ValidatePushedAuthorizationRequestContext context)
    {
        if (settings.Value.FindBank((string?)context.Request[LinkRequests.BankParameter]) is null)
        {
            context.Reject(Errors.InvalidRequest, $"The parameter \"{LinkRequests.BankParameter}\" names no bank of this gateway.");
        }

        return ValueTask.CompletedTask;
    }
}
