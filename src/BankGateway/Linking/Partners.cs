using BankGateway.Settings;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace BankGateway.Linking;

/// <summary>Keeps OpenIddict's list of partners the same as the one in the settings.</summary>
internal static class Partners
{
    public static async Task SaveAsync(IOpenIddictApplicationManager applications, PartnerSettings[] partners)
    {
        var known = new List<object>();
        await foreach (var application in applications.ListAsync())
        {
            known.Add(application);
        }

        foreach (var application in known)
        {
            if (!partners.Select(partner => partner.Id).Contains(await applications.GetClientIdAsync(application)))
            {
                await applications.DeleteAsync(application); // and with it everything that people allowed it
            }
        }

        foreach (var partner in partners)
        {
            var descriptor = Describe(partner);
            if (await applications.FindByClientIdAsync(partner.Id) is { } application)
            {
                await applications.UpdateAsync(application, descriptor);
            }
            else
            {
                await applications.CreateAsync(descriptor);
            }
        }
    }

    private static OpenIddictApplicationDescriptor Describe(PartnerSettings partner)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = partner.Id,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Systematic, // people are asked every time
            JsonWebKeySet = new JsonWebKeySet(),
            Permissions =
            {
                Permissions.Endpoints.PushedAuthorization,
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.GrantTypes.ClientCredentials,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + LinkPermissions.Account,
                Permissions.Prefixes.Scope + LinkPermissions.Payments,
                Permissions.Prefixes.Scope + LinkPermissions.Fees,
                Permissions.Prefixes.Scope + PartnerPermissions.PaymentStatus,
                Permissions.Prefixes.Scope + PartnerPermissions.AccountName,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange, Requirements.Features.PushedAuthorizationRequests },
        };
        descriptor.RedirectUris.UnionWith(partner.ReturnAddresses);
        foreach (var certificate in partner.Certificates)
        {
            descriptor.JsonWebKeySet.Keys.Add(JsonWebKeyConverter.ConvertFromX509SecurityKey(new X509SecurityKey(KeySettings.Read(certificate)!)));
        }

        return descriptor;
    }
}
