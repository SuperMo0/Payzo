using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// An order as the payer's bank gets it, and what the bank can do with the approval in it. Written after ADR 0004 and the W3C's Web
/// Authentication, level 3 (7.2), and not after the server, so that one can't repeat a mistake of the other. It has nothing but the message,
/// and the public key, which a bank has kept from another day.
/// </summary>
internal sealed record BankCheck(JsonElement Claims, XElement Order)
{
    private const int RandomBytes = 32;

    public JsonElement Approval => Claims.GetProperty("approval");

    /// <summary>The number of this message. One that is sent again has another.</summary>
    public string Number => Claims.GetProperty("jti").GetString()!;

    public byte[] PhoneData => Bytes("authenticatorData");

    /// <summary>What the phone's browser says it was asked, as its own bytes: the signature is over exactly these.</summary>
    public byte[] ClientData => Bytes("clientDataJSON");

    public byte[] Challenge => Base64Url.DecodeFromChars(JsonElement.Parse(ClientData).GetProperty("challenge").GetString()!);

    /// <summary>The signed messages with which Payzo ordered payments, in their order, also those that never arrived.</summary>
    public static BankCheck[] OrdersIn(Messenger messenger) =>
    [
        .. from jwt in messenger.AllSigned
           let parts = jwt.Split('.')
           where JsonElement.Parse(Base64Url.DecodeFromChars(parts[0])).GetProperty("typ").GetString()!.StartsWith("pain.001", StringComparison.Ordinal)
           let claims = JsonElement.Parse(Base64Url.DecodeFromChars(parts[1]))
           select new BankCheck(claims, XElement.Parse(claims.GetProperty("message").GetString()!)),
    ];

    /// <summary>
    /// The text whose hash the phone has signed, put together from the order. The three things in it that no order has room for come beside it: the
    /// fee, the secret number, and until when it could be approved.
    /// </summary>
    /// <param name="instead">Says something else than the order does, as if somebody had changed it.</param>
    public string Text(Func<string, string>? instead = null)
    {
        var amount = Order.Descendants().Single(part => part.Name.LocalName == "InstdAmt");
        var text = $$"""
            {"amount":"{{amount.Value}}","currency":"{{amount.Attribute("Ccy")!.Value}}","fee":"{{Said("fee")}}","from":{"account":"{{In("DbtrAcct")}}","bank":"{{In("DbtrAgt")}}"},"salt":"{{Said("salt")}}","to":{"account":"{{In("CdtrAcct")}}","bank":"{{In("CdtrAgt")}}"},"type":"payment-approval-1","uetr":"{{In("PmtId", "UETR")}}","until":"{{Said("until")}}"}
            """;
        return instead?.Invoke(text) ?? text;
    }

    /// <returns>What doesn't fit, or null if the owner of this key has approved exactly this order.</returns>
    public string? WhyNot(ECDsa key, string? text = null)
    {
        var asked = JsonElement.Parse(ClientData);
        byte[] signed = [.. PhoneData, .. SHA256.HashData(ClientData)];
        return asked.GetProperty("type").GetString() != "webauthn.get" ? "the kind"
            : asked.GetProperty("origin").GetString() != "https://payzo.example" ? "the page"
            : asked.TryGetProperty("crossOrigin", out var inside) && inside.GetBoolean() ? "the page around it"
            : !PhoneData.AsSpan(0, 32).SequenceEqual(SHA256.HashData("payzo.example"u8)) ? "the domain"
            : (PhoneData[32] & 0x04) == 0 ? "the check of the person"
            : !key.VerifyData(signed, Bytes("signature"), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence) ? "the signature"
            : Challenge.Length != RandomBytes + SHA256.HashSizeInBytes || !Challenge.AsSpan(RandomBytes).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? Text()))) ? "the payment"
            : null;
    }

    public byte[] Bytes(string name) => Base64Url.DecodeFromChars(Said(name));

    public string Said(string name) => Approval.GetProperty(name).GetString()!;

    private string In(string place, string name = "Id") =>
        Order.Descendants().Single(part => part.Name.LocalName == place).Descendants().Last(part => part.Name.LocalName == name).Value;
}
