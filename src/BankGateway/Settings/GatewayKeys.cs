using System.Security.Cryptography.X509Certificates;
using BankMessages;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BankGateway.Settings;

/// <summary>The gateway's own keys, ready to use. <see cref="GatewaySettings"/> has checked them.</summary>
internal sealed class GatewayKeys(IOptions<GatewaySettings> settings)
{
    /// <summary>The first one signs. Partners find the public half of each at <c>/.well-known/jwks</c>.</summary>
    public IReadOnlyList<ECDsaSecurityKey> Signing { get; } =
        [.. settings.Value.Keys.Signing.Select(pem => MessageKeys.Of(KeySettings.Read(pem)!.GetECDsaPrivateKey()!))];

    public X509Certificate2 Encryption { get; } = KeySettings.Read(settings.Value.Keys.Encryption)!;
}
