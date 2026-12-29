using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace BankMessages;

/// <summary>
/// Reads and writes ISO 20022 messages, each checked against ISO's own schema. .NET does that by itself, so there is no
/// code made from the schemas: we use a handful of their thousands of fields.
/// </summary>
public static class IsoMessages
{
    /// <summary>A customer's side asks for a balance.</summary>
    public const string BalanceQuestion = "camt.060.001.05";

    /// <summary>The bank says what is in an account.</summary>
    public const string BalanceAnswer = "camt.052.001.08";

    /// <summary>A customer's side tells the bank to pay.</summary>
    public const string PaymentOrder = "pain.001.001.09";

    /// <summary>The bank says how a payment stands.</summary>
    public const string PaymentStatus = "pain.002.001.10";

    /// <summary>The bank says what it booked for a payment. It is the same message as for a balance.</summary>
    public const string PaymentLines = BalanceAnswer;

    /// <summary>The bank says by itself that money has moved in an account.</summary>
    public const string MoneyMoved = "camt.054.001.08";

    /// <summary>Somebody who wants to pay asks whose account a number is.</summary>
    public const string NameQuestion = "acmt.023.001.04";

    /// <summary>The bank says whose it is, or that there is no such account.</summary>
    public const string NameAnswer = "acmt.024.001.04";

    /// <summary>In ISO's list of balances: what can be spent now (interim available).</summary>
    public const string AvailableNow = "ITAV";

    private static readonly ConcurrentDictionary<string, XmlSchemaSet> Schemas = new();

    /// <summary>Every element of a message is in the namespace of its kind.</summary>
    public static XNamespace NamespaceOf(string kind) => $"urn:iso:std:iso:20022:tech:xsd:{kind}";

    /// <param name="kind">Such as <see cref="BalanceQuestion"/>.</param>
    /// <param name="content">The one element inside of <c>Document</c>.</param>
    public static string Write(string kind, XElement content)
    {
        var text = new XElement(NamespaceOf(kind) + "Document", content).ToString(SaveOptions.DisableFormatting);
        _ = Read(kind, text); // so a mistake of ours shows here, and not on the other side
        return text;
    }

    /// <summary>
    /// Reads what somebody else wrote. A DTD, with which XML can open files and addresses or grow without end, is refused
    /// before anything in it happens.
    /// </summary>
    /// <returns>The one element inside of <c>Document</c>.</returns>
    /// <exception cref="BadMessageException">It isn't a message of this kind.</exception>
    public static XElement Read(string kind, string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            ValidationType = ValidationType.Schema,
            Schemas = Schemas.GetOrAdd(kind, ReadSchema),
            // Without this, a message in a namespace that nobody knows would pass unchecked.
            ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
        };
        settings.ValidationEventHandler += (_, _) => throw new BadMessageException($"It doesn't fit the schema of {kind}.");
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), settings);
            return XElement.Load(reader).Elements().First();
        }
        catch (XmlException)
        {
            throw new BadMessageException("It isn't XML, or has a DTD.");
        }
    }

    private static XmlSchemaSet ReadSchema(string kind)
    {
        using var file = typeof(IsoMessages).Assembly.GetManifestResourceStream($"{kind}.xsd")
            ?? throw new ArgumentException($"There is no schema of {kind}.", nameof(kind));
        using var reader = XmlReader.Create(file);
        var schemas = new XmlSchemaSet { XmlResolver = null };
        schemas.Add(targetNamespace: null, reader);
        schemas.Compile();
        return schemas;
    }
}
