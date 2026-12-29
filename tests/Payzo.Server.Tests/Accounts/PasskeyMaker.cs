using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// What a phone does after Face ID or a fingerprint: it makes a key, and signs with it. Written after the W3C's
/// Web Authentication, level 3, and not after the server, so that one can't repeat a mistake of the other. A real browser
/// does the same in <c>web/e2e/tests/lock.spec.ts</c>.
/// </summary>
public sealed class PasskeyMaker : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string? _owner;

    /// <summary>What the phone calls its key.</summary>
    public byte[] Id { get; init; } = RandomNumberGenerator.GetBytes(20);

    /// <summary>The page that asked.</summary>
    public string Origin { get; set; } = "https://payzo.example";

    /// <summary>The domain the key is for.</summary>
    public string Domain { get; set; } = "payzo.example";

    /// <summary>How often the key was used. A key that several phones share always says zero.</summary>
    public uint Counter { get; set; }

    /// <summary>Whether the phone looked at a face, a finger or its own code before it signed.</summary>
    public bool ChecksThePerson { get; set; } = true;

    /// <summary>Whether another page shows ours inside of it.</summary>
    public bool IsInsideAnotherPage { get; set; }

    /// <summary>What the browser says it was asked to do: <c>webauthn.get</c>, unless somebody uses what was signed for something else.</summary>
    public string? SaysItDid { get; set; }

    /// <summary>Whom the phone says the key belongs to. By default, whoever it was made for.</summary>
    public string? SaysItBelongsTo { get; set; }

    public string IdText => Base64Url.EncodeToString(Id);

    /// <summary>Whether the phone says that other phones of its owner can have the key too. It never changes for a key.</summary>
    public bool CanBeShared { get; set; } = true;

    /// <summary>What the browser adds to what the phone signs. The W3C lets it add anything.</summary>
    public string? BrowserAdds { get; set; }

    /// <summary>
    /// Whether it says that its key is of the kind from before Web Authentication (<c>appid</c>), which belonged to an address and not to a domain. Nobody signs
    /// that, so anybody can say it.
    /// </summary>
    public bool SaysItsKeyIsOfTheOldKind { get; set; }

    /// <summary>The public half, for somebody who checks a signature without the server.</summary>
    public ECDsa PublicKey => ECDsa.Create(_key.ExportParameters(includePrivateParameters: false));

    /// <summary>The same as the W3C writes it down (COSE, RFC 9053).</summary>
    public byte[] PublicKeyBytes => NewKey()[(16 + 2 + Id.Length)..];

    public byte[] PublicPoint => _key.ExportParameters(includePrivateParameters: false).Q.X!;

    /// <summary><c>navigator.credentials.create()</c></summary>
    public object Make(JsonElement options)
    {
        _owner = options.GetProperty("user").GetProperty("id").GetString();
        var clientData = ClientData("webauthn.create", options);
        var attestation = new CborWriter(CborConformanceMode.Ctap2Canonical);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString("none");
        attestation.WriteTextString("attStmt");
        attestation.WriteStartMap(0);
        attestation.WriteEndMap();
        attestation.WriteTextString("authData");
        attestation.WriteByteString([.. PhoneData(hasKey: true), .. NewKey()]);
        attestation.WriteEndMap();
        return new
        {
            id = IdText,
            rawId = IdText,
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                attestationObject = Base64Url.EncodeToString(attestation.Encode()),
                transports = (string[])["internal", "hybrid"],
            },
        };
    }

    /// <summary><c>navigator.credentials.get()</c></summary>
    public object Use(JsonElement options)
    {
        var clientData = ClientData(SaysItDid ?? "webauthn.get", options);
        var phoneData = PhoneData(hasKey: false);
        var signature = _key.SignData(
            [.. phoneData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new
        {
            id = IdText,
            rawId = IdText,
            type = "public-key",
            clientExtensionResults = new { appid = SaysItsKeyIsOfTheOldKind },
            extensions = new { appid = SaysItsKeyIsOfTheOldKind }, // the same, as it was called once
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                authenticatorData = Base64Url.EncodeToString(phoneData),
                signature = Base64Url.EncodeToString(signature),
                userHandle = SaysItBelongsTo is { } other ? Base64Url.EncodeToString(Encoding.UTF8.GetBytes(other)) : _owner,
            },
        };
    }

    /// <summary>The same phone with the same key, that does something in another way. This one stays as it is.</summary>
    public PasskeyMaker But(Action<PasskeyMaker> change)
    {
        var other = (PasskeyMaker)MemberwiseClone();
        change(other);
        return other;
    }

    public void Dispose() => _key.Dispose();

    private byte[] ClientData(string type, JsonElement options)
    {
        var said = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["challenge"] = options.GetProperty("challenge").GetString(),
            ["origin"] = Origin,
            ["crossOrigin"] = IsInsideAnotherPage,
        };
        if (BrowserAdds is not null)
        {
            said["added"] = BrowserAdds;
        }

        return JsonSerializer.SerializeToUtf8Bytes(said);
    }

    /// <summary>"Authenticator data" (6.1): the domain, what the phone checked, and the counter.</summary>
    private byte[] PhoneData(bool hasKey)
    {
        const int somebodyIsThere = 0x01, itIsTheOwner = 0x04, canBeShared = 0x08, isShared = 0x10, keyFollows = 0x40;
        var flags = somebodyIsThere | (CanBeShared ? canBeShared | isShared : 0) | (ChecksThePerson ? itIsTheOwner : 0) | (hasKey ? keyFollows : 0);
        var counter = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(counter, Counter);
        return [.. SHA256.HashData(Encoding.UTF8.GetBytes(Domain)), (byte)flags, .. counter];
    }

    /// <summary>"Attested credential data" (6.5.1): which kind of phone, the name of the key, and its public half.</summary>
    private byte[] NewKey()
    {
        var point = _key.ExportParameters(includePrivateParameters: false).Q;
        var publicKey = new CborWriter(CborConformanceMode.Ctap2Canonical);
        publicKey.WriteStartMap(5);
        foreach (var (name, value) in ((int, int)[])[(1, 2), (3, -7), (-1, 1)]) // two coordinates, ES256, P-256
        {
            publicKey.WriteInt32(name);
            publicKey.WriteInt32(value);
        }

        publicKey.WriteInt32(-2);
        publicKey.WriteByteString(point.X!);
        publicKey.WriteInt32(-3);
        publicKey.WriteByteString(point.Y!);
        publicKey.WriteEndMap();

        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)Id.Length);
        return [.. new byte[16], .. length, .. Id, .. publicKey.Encode()];
    }
}
