using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using Payzo.Server.Database;
using StackExchange.Redis;
using static OpenIddict.Client.OpenIddictClientEvents;
using static OpenIddict.Client.OpenIddictClientHandlers;

namespace Payzo.Server.Modules.Banks.Connections.Gateway;

/// <summary>
/// OpenIddict makes sure that an answer belongs to the same browser and the same bank. This adds that the same customer has
/// to be signed in there, and that an answer counts once. It runs before the bank hears about the answer, so nobody can use
/// up somebody else's.
/// </summary>
internal sealed class LinkBelongsToThisPerson(IConnectionMultiplexer redis) : IOpenIddictClientHandler<ProcessAuthenticationContext>
{
    /// <summary>Who started the link. It travels in the state, which only this server can make or read.</summary>
    public const string CustomerProperty = "customer";

    public const string NotTheirs = "not_theirs";
    public const string UsedBefore = "used_before";

    /// <summary>How long a person has at the bank, and to unlock the app when they are back. The bank's page ends earlier.</summary>
    public static readonly TimeSpan LinkLasts = TimeSpan.FromMinutes(12);

    public static OpenIddictClientHandlerDescriptor Descriptor { get; } =
        OpenIddictClientHandlerDescriptor.CreateBuilder<ProcessAuthenticationContext>()
            .AddFilter<OpenIddictClientHandlerFilters.RequireStateTokenPrincipal>()
            .UseSingletonHandler<LinkBelongsToThisPerson>()
            .SetOrder(ValidateRequestForgeryProtection.Descriptor.Order + 500)
            .Build();

    public async ValueTask HandleAsync(ProcessAuthenticationContext context)
    {
        var customer = context.Transaction.GetHttpRequest()!.HttpContext.RequestServices.GetRequiredService<CurrentCustomer>();
        if (!customer.IsKnown || context.Properties.GetValueOrDefault(CustomerProperty) != customer.Id.ToString())
        {
            context.Reject(NotTheirs, "Another customer started this link.");
            return;
        }

        // A second try would make the bank think that the code was stolen, and end the link that the first one made.
        var link = context.StateTokenPrincipal!.GetClaim(OpenIddictConstants.Claims.Private.Nonce);
        if (!await redis.GetDatabase().StringSetAsync($"bank-link-used:{link}", "yes", LinkLasts * 2, When.NotExists))
        {
            context.Reject(UsedBefore, "This answer was used before.");
        }
    }
}
