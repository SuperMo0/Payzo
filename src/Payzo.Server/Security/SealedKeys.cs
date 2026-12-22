using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Payzo.Server.Security;

/// <summary>
/// Puts a seal on each key of Data Protection, and uses only keys that have one. Data Protection itself believes every
/// key it finds in its table. So whoever can write to the database could add one of their own, and the server would
/// accept what they encrypt with it. The certificate doesn't help: it only locks, and locking takes no secret.
/// </summary>
internal sealed partial class SealedKeys(IXmlRepository table, KeyedHash hash, ILogger<SealedKeys> logger) : IXmlRepository
{
    private const string Seal = "seal";

    public void StoreElement(XElement element, string friendlyName)
    {
        var key = XElement.Parse(TextOf(element)); // as it will be read
        key.SetAttributeValue(Seal, SealOf(key));
        table.StoreElement(key, friendlyName);
    }

    /// <exception cref="NoUsableKeyException">There are keys, but none is ours. With an empty answer, <c>migrate</c> would make a new one.</exception>
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var all = table.GetAllElements();
        XElement[] ours = [.. all.Where(IsOurs)];
        return ours.Length > 0 || all.Count == 0 ? ours : throw new NoUsableKeyException();
    }

    private bool IsOurs(XElement key)
    {
        var seal = (string?)key.Attribute(Seal) ?? "";
        key.SetAttributeValue(Seal, null);
        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(seal), Encoding.UTF8.GetBytes(SealOf(key))))
        {
            return true;
        }

        _ = Guid.TryParse((string?)key.Attribute("id"), out var id); // whatever else stands there stays out of the log
        KeyRefused(id);
        return false;
    }

    private string SealOf(XElement key) => hash.Of("key-ring", TextOf(key));

    private static string TextOf(XElement key) => key.ToString(SaveOptions.DisableFormatting);

    [LoggerMessage(LogLevel.Error, "Data Protection's key {KeyId} has no seal of this server and isn't used. Somebody added or changed it in the database, or Keys:Hashing is wrong.")]
    private partial void KeyRefused(Guid keyId);
}

/// <summary>Everything that is encrypted is unreadable now, and new keys would only hide it.</summary>
internal sealed class NoUsableKeyException() : Exception(
    "The database has keys of Data Protection, and this server can use none of them. Keys:Hashing or Keys:DataProtection is wrong.");
