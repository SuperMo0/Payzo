using System.Security.Cryptography.X509Certificates;
using BankMessages;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Payzo.Server.Modules.Banks.Keys;

/// <summary>
/// The only way to the keys with which Payzo speaks to banks. Today they come from the settings. Google's key service, or
/// a hardware module in a data centre in Syria, takes their place by implementing this, and nothing else changes: .NET's
/// certificates and keys can stand for one that never leaves its hardware.
/// </summary>
internal interface IBankingKeys
{
    /// <summary>Shows a bank that it is Payzo that connects. It is a client's certificate for TLS (RFC 8705).</summary>
    X509Certificate2 Connection { get; }

    /// <summary>Signs messages to banks.</summary>
    ECDsaSecurityKey Messages { get; }

    /// <summary>The key above, one that comes next, and one that was used until now. Banks learn their public halves.</summary>
    IReadOnlyList<ECDsaSecurityKey> AllForMessages { get; }
}

/// <summary>For a developer's computer, the tests, and the time before a key service.</summary>
internal sealed class BankingKeysFromSettings(IOptions<Security.Keys> keys) : IBankingKeys
{
    public X509Certificate2 Connection { get; } = Security.Keys.ReadCertificate(keys.Value.BankConnection)!; // checked at start-up

    public ECDsaSecurityKey Messages => AllForMessages[0];

    public IReadOnlyList<ECDsaSecurityKey> AllForMessages { get; } =
        [.. keys.Value.BankMessages.Select(pem => MessageKeys.Of(Security.Keys.ReadCertificate(pem)!.GetECDsaPrivateKey()!))];
}
