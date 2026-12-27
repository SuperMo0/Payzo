using System.Buffers.Text;

namespace Payzo.Server.Modules.Payments.QrCodes;

/// <summary>What the text of a code turned out to be.</summary>
internal enum QrCodeKind
{
    /// <summary>Something else, such as a link or the code of another payment service.</summary>
    NotOurs,

    /// <summary>It says that it is one of ours, but Payzo never wrote it like that. Somebody has edited it, or it was read wrong.</summary>
    Damaged,

    /// <summary>A person's own code, as Payzo writes it. Whether there is such a person, only <see cref="QrCodeStore"/> knows.</summary>
    Person,
}

/// <summary>
/// What stands in a code of Payzo: that it is one, and the id of it. No name, because anybody could write another one into it, and a
/// payer has to read the one that the bank says. No number and no account either. docs/adr/0012-qr-codes.md has the reasons.
/// </summary>
internal static class QrCodeText
{
    /// <summary>
    /// The name that no other payment service has, so that everybody knows whose code it is. It is a random number (a UUID, 4.7.11.2), and not a
    /// web address, because Payzo can move to another one, and codes that somebody has printed stay. The app looks for it too:
    /// <c>qr-text.ts</c>. It never changes.
    /// </summary>
    public const string Payzo = "7efcdaee36324305b71a3990ab027820";

    /// <summary>Of the fields from 26 to 51, which are free for any payment service, this is ours.</summary>
    private const string OurField = "26";

    /// <summary>Inside of our field.</summary>
    private const string NameField = "00";

    private const string IdField = "01";

    public static string Of(Guid id) => EmvQrCode.WithChecksum(EmvQrCode.Fields(
        ("00", "01"), // the version of the format
        ("01", "11"), // it can be used many times
        (OurField, EmvQrCode.Fields((NameField, Payzo), (IdField, Base64Url.EncodeToString(id.ToByteArray(bigEndian: true))))),
        ("52", "0000"), // no kind of shop
        ("53", "760"), // Syrian pounds
        ("58", "SY"),
        ("59", "Payzo"), // these two have to be there, and say nothing about the person. The second one is a city, and as short as it can
        ("60", "SY"))); // be: with three signs more, the code would need smaller squares

    /// <param name="id">The id in it, if it is the code of a person.</param>
    public static QrCodeKind Read(string text, out Guid id)
    {
        id = default;
        if (!text.Contains(Payzo, StringComparison.Ordinal))
        {
            return QrCodeKind.NotOurs;
        }

        if (!EmvQrCode.TryRead(text, out var fields) || !fields.TryGetValue(OurField, out var ours)
            || !EmvQrCode.TryReadFields(ours, out var inside) || !inside.TryGetValue(IdField, out var written)
            || !Base64Url.IsValid(written, out var length) || length != 16)
        {
            return QrCodeKind.Damaged;
        }

        // The checksum has no key, so anybody can make a good one. So everything else in it has to be exactly what we write, too.
        id = new(Base64Url.DecodeFromChars(written), bigEndian: true);
        return text.Length > 0 ? QrCodeKind.Person : QrCodeKind.Damaged;
    }
}
