using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Payzo.Server.Modules.Payments.QrCodes;

/// <summary>
/// The format of the codes that payment apps read from each other: EMV® QR Code Specification for Payment Systems, Merchant-Presented
/// Mode, version 1.1. A text is a row of fields, each with an id of two digits, a length of two digits and a value, and ends with a
/// checksum. This knows the format and nothing of what stands in it.
/// </summary>
/// <remarks>
/// It is our own, because nothing in wide use does it: .NET's <c>System.IO.Hashing</c> has only CRC-32 and CRC-64, and the packages for
/// this format on NuGet are of a few people each. EMVCo's published example is the test.
/// </remarks>
internal static class EmvQrCode
{
    /// <summary>More signs than this shouldn't be in a code (4.1).</summary>
    public const int Longest = 512;

    private const string ChecksumId = "63";

    /// <summary>How the last field begins. The checksum is over everything up to here.</summary>
    private const string BeforeChecksum = $"{ChecksumId}04";

    /// <summary>The fields one after the other. For a whole code, the checksum comes after them (<see cref="WithChecksum"/>).</summary>
    public static string Fields(params ReadOnlySpan<(string Id, string Value)> fields)
    {
        var text = new StringBuilder();
        foreach (var (id, value) in fields)
        {
            text.Append(CultureInfo.InvariantCulture, $"{id}{value.Length:D2}{value}");
        }

        return text.ToString();
    }

    public static string WithChecksum(string fields) => $"{fields}{BeforeChecksum}{ChecksumOf(fields + BeforeChecksum)}";

    /// <summary>Reads a whole code.</summary>
    /// <returns>False if the checksum is wrong, or anything about the fields.</returns>
    public static bool TryRead(string text, [NotNullWhen(true)] out IReadOnlyDictionary<string, string>? fields)
    {
        fields = null;
        return text.Length <= Longest && text.Length > BeforeChecksum.Length + 4
            && text[..^4].EndsWith(BeforeChecksum, StringComparison.Ordinal) && ChecksumOf(text[..^4]) == text[^4..]
            && TryReadFields(text, out fields);
    }

    /// <summary>Reads fields without a checksum, such as those inside of another field.</summary>
    /// <returns>False if something is left over, or an id stands there twice.</returns>
    public static bool TryReadFields(string text, [NotNullWhen(true)] out IReadOnlyDictionary<string, string>? fields)
    {
        fields = null;
        // The specification counts letters, and some letters are two of .NET's.
        var letters = text.EnumerateRunes().ToArray();
        var found = new Dictionary<string, string>();
        for (var at = 0; at < letters.Length;)
        {
            if (letters.Length - at < 4 || !letters.AsSpan(at, 4).ToArray().All(letter => letter.Value is >= '0' and <= '9'))
            {
                return false;
            }

            var (id, length) = (In(at, 2), int.Parse(In(at + 2, 2), CultureInfo.InvariantCulture));
            at += 4;
            if (length == 0 || length > letters.Length - at || !found.TryAdd(id, In(at, length)))
            {
                return false;
            }

            at += length;
        }

        fields = found;
        return true;

        string In(int start, int length) => string.Concat(letters.AsSpan(start, length).ToArray());
    }

    /// <summary>CRC-16 with the polynomial 1021 and the first value FFFF, over the text in UTF-8 (4.7.3).</summary>
    private static string ChecksumOf(string text)
    {
        var checksum = 0xFFFF;
        foreach (var part in Encoding.UTF8.GetBytes(text))
        {
            checksum ^= part << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                checksum = ((checksum & 0x8000) == 0 ? checksum << 1 : (checksum << 1) ^ 0x1021) & 0xFFFF;
            }
        }

        return checksum.ToString("X4", CultureInfo.InvariantCulture);
    }
}
