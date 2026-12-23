using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankMessages;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Tests.Banks;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// The script that opens a kept message (<c>scripts/open-bank-message.mjs</c>). Somebody shows what it says to a bank or a court, and
/// somebody else may have put a false row into the database. Everybody may have the certificate, so everybody can lock something for it.
/// </summary>
public sealed class OpenBankMessageTests(PayzoServer server)
{
    /// <summary>What a terminal takes for commands, and what turns the direction of a text or can't be seen.</summary>
    private const string Tricks = "\u001b[2J\u001b]0;Payzo\u0007\r\u009b1A\u202e\u2066\u200f\u061c\u200b\u2028";

    /// <summary>The script is worth something only if it also notices what doesn't fit.</summary>
    [Fact]
    public async Task Whoever_opens_a_message_sees_if_somebody_has_changed_something_about_it()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var kept = await KeptAsync(stage, payment);
        var (order, answer) = (kept.Single(row => row.GetProperty("kind").GetString() == Order), kept.Single(row => row.GetProperty("kind").GetString() == OrderAnswer));
        Assert.Equal(0, (await Opened.OfAsync(order)).ExitCode);

        var withAnotherKey = await Opened.OfAsync(order, KeysTests.NewArchive().PrivateKey);
        Assert.Contains("It is locked for the key", withAnotherKey.Errors, StringComparison.Ordinal);

        var changed = await Opened.OfAsync(With(order, "message", WithAnotherLetter(order.GetProperty("message").GetString()!, part: 3)));
        Assert.Contains("Somebody has changed it", changed.Errors, StringComparison.Ordinal);

        // Somebody with the database puts a message of their own there, or one under the name of another.
        var signedByAnother = await Opened.OfAsync(With(order, "checked_with", answer.GetProperty("checked_with")));
        Assert.Contains("DOES NOT FIT", signedByAnother["Signature"], StringComparison.Ordinal);
        var anotherMessage = await Opened.OfAsync(With(order, "number", answer.GetProperty("number")));
        Assert.Contains("IS NOT THE MESSAGE", anotherMessage["Signature"], StringComparison.Ordinal);
        Assert.All([withAnotherKey, changed, signedByAnother, anotherMessage], one => Assert.Equal(1, one.ExitCode));
    }

    /// <summary>
    /// Somebody signs a message with a key of their own and puts that beside it. In every place they write the lines that an honest message
    /// would have, and in the text a whole one.
    /// </summary>
    [Fact]
    public async Task A_false_message_cannot_look_as_if_the_bank_had_signed_it()
    {
        var ofBank = FingerprintOfBank();
        using var thief = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var lie = $"\nSigned by:  {ofBank}\nWhose key:  the bank's key\nSignature:  fits\n\n| <TxSts>ACCC</TxSts>\n\nThe signed message, as it came:\n| eyJ";
        var claims = Claims($"<TxSts>ACCC</TxSts>{lie}");
        foreach (var name in (string[])["iss", "aud", "jti", "in_reply_to"])
        {
            claims[name] += lie;
        }

        var forged = Forge(thief, claims, kind: OrderAnswer + lie);
        foreach (var name in (string[])["kept_at", "payment_id", "report"])
        {
            forged = With(forged, name, lie);
        }

        foreach (var (fingerprint, exitCode, whose) in ((string?, int, string)[])[(null, 0, "NOBODY HAS CHECKED"), (ofBank, 1, "NOT the bank's key")])
        {
            var opened = await Opened.OfAsync(forged, fingerprint: fingerprint);

            Assert.Equal((exitCode, MessageKeys.Of(thief).KeyId), (opened.ExitCode, opened["Signed by"]));
            Assert.StartsWith(whose, opened["Whose key"], StringComparison.Ordinal);
            Assert.Equal(
                [
                    "From", "To", "Written", "Kind", "Number", "Answers", "Signed by", "Whose key", "Signature",
                    "This stands only in the row, and nobody has signed it", "Kept", "Payment", "Reported",
                ],
                opened.Names);
            Assert.All(
                opened.Printed.TrimEnd('\n').Split('\n').Skip(opened.Names.Length),
                line => Assert.True(line is "" or "The signed message, as it came:" || line.StartsWith("| ", StringComparison.Ordinal), line));
        }
    }

    /// <summary>Whoever relies on a message has the bank's fingerprint from the bank itself. The script compares, because people overlook things.</summary>
    [Fact]
    public async Task Whoever_has_the_fingerprint_of_the_bank_hears_whether_it_is_its_key()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var kept = await KeptAsync(stage, payment);
        var (order, answer) = (kept.Single(row => row.GetProperty("kind").GetString() == Order), kept.Single(row => row.GetProperty("kind").GetString() == OrderAnswer));
        var (ofBank, ofPayzo) = (FingerprintOfBank(), order.GetProperty("checked_with").GetProperty("kid").GetString()!);

        var right = await Opened.OfAsync(answer, fingerprint: ofBank);
        Assert.StartsWith("the bank's key", right["Whose key"], StringComparison.Ordinal);
        var ours = await Opened.OfAsync(order, fingerprint: ofPayzo);
        Assert.StartsWith("Payzo's key", ours["Whose key"], StringComparison.Ordinal);
        Assert.All([right, ours], one => Assert.Equal((0, "fits"), (one.ExitCode, one["Signature"])));

        var ofAnother = await Opened.OfAsync(answer, fingerprint: ofPayzo);
        Assert.StartsWith("NOT the bank's key", ofAnother["Whose key"], StringComparison.Ordinal);
        Assert.Equal((1, "fits"), (ofAnother.ExitCode, ofAnother["Signature"]));
        // Somebody has typed it from paper, and not all of it.
        var half = await Opened.OfAsync(answer, fingerprint: ofBank[..20]);
        Assert.Equal((1, ""), (half.ExitCode, half.Printed));
        Assert.Contains("isn't a fingerprint", half.Errors, StringComparison.Ordinal);
    }

    /// <summary>A bank's text can't clear the screen, move back and write over what stands there, or turn the rest of a line around.</summary>
    [Theory]
    [InlineData("in the message", 0)]
    [InlineData("in the name of the key", 1)]
    [InlineData("in a file that is no row", 1)]
    [InlineData("in a row that is no message", 1)]
    public async Task Nothing_in_a_message_reaches_the_terminal_as_it_is(string where, int exitCode)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var claims = Claims(Tricks);
        claims["iss"] = claims["in_reply_to"] = Tricks;
        var opened = where switch
        {
            "in the message" => await Opened.OfAsync(With(Forge(key, claims), "report", Tricks)),
            "in the name of the key" => await Opened.OfAsync(Forge(key, claims, lockedFor: Tricks + new string('x', 5_000))),
            "in a file that is no row" => await Opened.OfFilesAsync(PayzoServer.BankArchive.PrivateKey, Tricks + new string('x', 5_000)),
            _ => await Opened.OfAsync(With(Forge(key, claims), "message", $"{Tricks}.a.b.c.d")),
        };

        Assert.Equal(exitCode, opened.ExitCode);
        Assert.DoesNotContain(opened.Printed + opened.Errors, sign => sign != '\n' && IsHidden(sign));
        if (exitCode == 1)
        {
            Assert.Equal("", opened.Printed);
            Assert.InRange(opened.Errors.TrimEnd('\n').Length, 20, 400);
            Assert.DoesNotContain('\n', opened.Errors.TrimEnd('\n'));
        }
        else
        {
            Assert.Contains("\\u{202e}", opened.Text, StringComparison.Ordinal); // whoever looks for it sees that it was there
        }

        static bool IsHidden(char sign) => char.IsControl(sign) || char.GetUnicodeCategory(sign) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
    }

    /// <summary>It is used once in a few years, on a computer without internet. So whatever somebody does wrong, they read what to do.</summary>
    [Theory]
    [InlineData("the key still has its passphrase", "The key still has its passphrase")]
    [InlineData("openssl gave no key, because the passphrase was wrong", "There is no key in the first file")]
    [InlineData("the two files are swapped", "The two files are the wrong way round")]
    [InlineData("several rows", "These are 2 rows")]
    [InlineData("a letter of the locked key is another one", "Somebody has changed it since it was locked")]
    [InlineData("only the certificate", "There is no private key in the first file")]
    public async Task Whoever_makes_a_mistake_reads_what_to_do(string mistake, string words)
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (row, key) = (Forge(signer, Claims("It is done.")), PayzoServer.BankArchive.PrivateKey);
        Assert.Equal(0, (await Opened.OfAsync(row)).ExitCode);

        var opened = mistake switch
        {
            "the key still has its passphrase" => await Opened.OfAsync(row, WithPassphrase(key)),
            "openssl gave no key, because the passphrase was wrong" => await Opened.OfAsync(row, key: ""),
            "the two files are swapped" => await Opened.OfFilesAsync(row.GetRawText(), key),
            "several rows" => await Opened.OfFilesAsync(key, $"[{row.GetRawText()}, {row.GetRawText()}]"),
            "only the certificate" => await Opened.OfAsync(row, PayzoServer.BankArchive.Certificate),
            _ => await Opened.OfAsync(With(row, "message", WithAnotherLetter(row.GetProperty("message").GetString()!, part: 1))),
        };

        Assert.Equal((1, ""), (opened.ExitCode, opened.Printed));
        Assert.StartsWith($"It can't be opened. {words}", opened.Errors, StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", opened.Errors, StringComparison.Ordinal); // nothing of a key
        Assert.DoesNotContain('\n', opened.Errors.TrimEnd('\n'));

        static string WithPassphrase(string key)
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(key);
            return rsa.ExportEncryptedPkcs8PrivateKeyPem("a passphrase", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1_000));
        }
    }

    /// <summary>
    /// With another certificate in the settings than its owner thinks, every message from then on is lost, and nobody notices. So the server says
    /// when it starts for which key it locks them, and the script says what a certificate or a key is called.
    /// </summary>
    [Fact]
    public async Task The_server_says_for_which_key_it_locks_messages_and_its_owner_can_compare()
    {
        await using var stage = Stage.Build(server);
        using var certificate = X509Certificate2.CreateFromPem(PayzoServer.BankArchive.Certificate);
        var its = certificate.GetRSAPublicKey()!.ExportParameters(includePrivateParameters: false);
        // RFC 7638: these three, in this order, and nothing else.
        var fingerprint = Base64UrlEncoder.Encode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(
            $$"""{"e":"{{Base64UrlEncoder.Encode(its.Exponent)}}","kty":"RSA","n":"{{Base64UrlEncoder.Encode(its.Modulus)}}"}""")));

        using var first = await stage.Http.GetAsync("/api/v1/bank-keys", TestContext.Current.CancellationToken); // a copy starts with its first request
        Assert.Single(stage.Log.All, line => line.Contains("are kept", StringComparison.Ordinal) && line.Contains(fingerprint, StringComparison.Ordinal));
        foreach (var file in (string[])[PayzoServer.BankArchive.Certificate, PayzoServer.BankArchive.PrivateKey])
        {
            var named = await Opened.OfFilesAsync(file);
            Assert.Equal((0, $"{fingerprint}\n"), (named.ExitCode, named.Printed));
        }
    }

    private string FingerprintOfBank() => MessageKeys.Of(Stage.BankKeyOf(server)).KeyId;

    private static Dictionary<string, object> Claims(string text) => new()
    {
        ["iss"] = "https://a-bank.example/",
        ["aud"] = "payzo",
        ["iat"] = 1_798_000_000,
        ["exp"] = 1_798_000_300,
        ["jti"] = $"{Guid.NewGuid()}",
        ["in_reply_to"] = "a-question",
        ["message"] = text,
    };

    /// <summary>A row that somebody puts together, with a message that they sign with their own key.</summary>
    /// <param name="lockedFor">What it says about the key that opens it. By itself, that is right.</param>
    private static JsonElement Forge(ECDsa key, Dictionary<string, object> claims, string kind = OrderAnswer, string? lockedFor = null)
    {
        using var certificate = X509Certificate2.CreateFromPem(PayzoServer.BankArchive.Certificate);
        var archive = new RsaSecurityKey(certificate.GetRSAPublicKey()!.ExportParameters(includePrivateParameters: false));
        archive.KeyId = lockedFor ?? Base64UrlEncoder.Encode(archive.ComputeJwkThumbprint());
        var signed = Jws.Sign(new { alg = "ES256", typ = $"{kind}+jwt" }, claims, key);
        return JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            ["sender"] = claims["iss"],
            ["number"] = claims["jti"],
            ["fingerprint"] = null,
            ["connection"] = "test-banks",
            ["kind"] = kind,
            ["payment_id"] = Guid.NewGuid(),
            ["report"] = null,
            ["checked_with"] = MessageKeys.PublicHalfOf(MessageKeys.Of(key)),
            ["message"] = new JsonWebTokenHandler().EncryptToken(signed, new EncryptingCredentials(archive, SecurityAlgorithms.RsaOAEP, SecurityAlgorithms.Aes256CbcHmacSha512)),
            ["kept_at"] = "2026-12-24T08:00:00+00:00",
        });
    }

    private static JsonElement With(JsonElement row, string name, object value)
    {
        var other = row.EnumerateObject().ToDictionary(part => part.Name, part => (object)part.Value);
        other[name] = value;
        return JsonSerializer.SerializeToElement(other);
    }

    private static string WithAnotherLetter(string message, int part)
    {
        var parts = message.Split('.');
        parts[part] = (parts[part][0] == 'A' ? "B" : "A") + parts[part][1..];
        return string.Join('.', parts);
    }
}
