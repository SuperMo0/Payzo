using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging;

namespace BankGateway.Protection;

/// <summary>
/// Signs each key of Data Protection, and uses only keys with a good signature. Data Protection itself believes every key
/// in its table. So whoever can write to the database could add one, and make tokens with it that the gateway accepts. That
/// a key is locked with our certificate shows nothing, because anybody can do that.
/// </summary>
/// <param name="table">Where the keys are.</param>
/// <param name="certificates">The first one signs. A key counts if any of them signed it.</param>
/// <param name="logger">Says which key is refused.</param>
internal sealed partial class SealedKeys(IXmlRepository table, IReadOnlyList<X509Certificate2> certificates, ILogger<SealedKeys> logger) : IXmlRepository
{
    private const string Seal = "seal";

    public void StoreElement(XElement element, string friendlyName)
    {
        var key = XElement.Parse(TextOf(element)); // as it will be read
        using var ours = certificates[0].GetRSAPrivateKey()!;
        key.SetAttributeValue(Seal, Convert.ToBase64String(ours.SignData(BytesOf(key), HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
        table.StoreElement(key, friendlyName);
    }

    /// <exception cref="NoUsableKeyException">There are keys, but none is ours. With an empty answer, a new one would be made.</exception>
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var all = table.GetAllElements();
        XElement[] ours = [.. all.Where(IsOurs)];
        return ours.Length > 0 || all.Count == 0 ? ours : throw new NoUsableKeyException();
    }

    private bool IsOurs(XElement key)
    {
        var seal = new byte[1024]; // enough for an RSA key of 8192 bits
        var isText = Convert.TryFromBase64String((string?)key.Attribute(Seal) ?? "", seal, out var length);
        key.SetAttributeValue(Seal, null);
        if (isText && certificates.Any(IsFrom))
        {
            return true;
        }

        _ = Guid.TryParse((string?)key.Attribute("id"), out var id); // whatever else stands there stays out of the log
        KeyRefused(id);
        return false;

        bool IsFrom(X509Certificate2 certificate)
        {
            using var signer = certificate.GetRSAPublicKey()!;
            return signer.VerifyData(BytesOf(key), seal.AsSpan(0, length), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
    }

    private static byte[] BytesOf(XElement key) => Encoding.UTF8.GetBytes(TextOf(key));

    private static string TextOf(XElement key) => key.ToString(SaveOptions.DisableFormatting);

    [LoggerMessage(LogLevel.Error, "Data Protection's key {KeyId} isn't signed by any certificate in Gateway:Keys:Encryption and isn't used. Somebody added or changed it in the database, or its certificate is missing in the settings.")]
    private partial void KeyRefused(Guid keyId);
}

/// <summary>Every link would end, and new keys would only hide why.</summary>
internal sealed class NoUsableKeyException() : Exception(
    "The gateway's database has keys of Data Protection, and none belongs to a certificate in Gateway:Keys:Encryption. Put back the one that is missing.");
