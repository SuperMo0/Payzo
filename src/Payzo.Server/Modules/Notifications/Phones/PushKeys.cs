using System.Buffers.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Options;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <summary>Our keys for notifications, as browsers and the services behind them want them (RFC 8292).</summary>
internal sealed class PushKeys : IDisposable
{
    private readonly Dictionary<string, VapidAuthentication> _keys = [];

    public PushKeys(IOptions<Keys> keys, IOptions<PushSettings> settings)
    {
        foreach (var pem in keys.Value.Push)
        {
            using var certificate = Keys.ReadCertificate(pem)!; // checked when the server started
            using var key = certificate.GetECDsaPrivateKey()!;
            var parameters = key.ExportParameters(includePrivateParameters: true);
            var publicKey = Base64Url.EncodeToString([PointFollows, .. parameters.Q.X!, .. parameters.Q.Y!]);
            Newest ??= publicKey;
            _keys[publicKey] = new(publicKey, Base64Url.EncodeToString(parameters.D)) { Subject = settings.Value.Contact };
            CryptographicOperations.ZeroMemory(parameters.D);
        }
    }

    /// <summary>What a point on the curve begins with when both its numbers follow.</summary>
    private const byte PointFollows = 4;

    /// <summary>What a browser needs to switch notifications on. It isn't secret.</summary>
    public string Newest { get; } = null!;

    /// <returns>Null for a key that isn't in the settings any more. Notifications for a phone that was given that one can't be sent.</returns>
    public VapidAuthentication? Find(string publicKey) => _keys.GetValueOrDefault(publicKey);

    /// <summary>Whether this is a point on the curve of these keys, as every browser has one of its own.</summary>
    public static bool IsPublicKey(string text)
    {
        var bytes = new byte[65];
        if (!Base64Url.TryDecodeFromChars(text, bytes, out var length) || length != bytes.Length || bytes[0] != PointFollows)
        {
            return false;
        }

        try
        {
            using var _ = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = bytes[1..33], Y = bytes[33..] } });
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        foreach (var key in _keys.Values)
        {
            key.Dispose();
        }
    }
}
