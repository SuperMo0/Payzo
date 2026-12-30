using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The two doors for payments, and the one for names, open only for a message that Payzo has signed, that is for this bank, and that counts now. The
/// same goes for the balance (<see cref="SignedQuestionTests"/>). Certificate and token are right in all of these.
/// </summary>
public sealed class SignedPaymentTests(PayzoServer server) : PaymentsByHand(server)
{
    public static TheoryData<string, string, object?> WrongEnvelopes
    {
        get
        {
            var data = new TheoryData<string, string, object?>();
            foreach (var address in (string[])["payments", "payment-status", "account-name"])
            {
                foreach (var wrong in SignedQuestionTests.WrongEnvelopes)
                {
                    data.Add(address, wrong.Data.Item1, wrong.Data.Item2);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(WrongEnvelopes))]
    public async Task A_payment_message_whose_envelope_is_wrong_is_refused(string address, string name, object? value)
    {
        using var client = Server.Bank.NewClient(Ours);
        var (token, kind, payment, message) = await PrepareAsync(client, address);
        var payload = PayloadOf(message);
        payload[name] = SignedQuestionTests.ValueOf(value);

        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, token, address, await SignAsync(kind, payload)));

        await NothingHappenedAsync(client, address, payment);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, token, address, kind, message)).Http); // the right one works
    }

    [Theory]
    [InlineData("payments")]
    [InlineData("payment-status")]
    [InlineData("account-name")]
    public async Task A_payment_message_that_Payzo_did_not_sign_is_refused(string address)
    {
        using var client = Server.Bank.NewClient(Ours);
        var (token, kind, payment, message) = await PrepareAsync(client, address);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (kid, payload) = (await OurKeyIdAsync(), PayloadOf(message));

        object Header(string key, string algorithm = "ES256", string? type = null) => new { alg = algorithm, typ = type ?? $"{kind}+jwt", kid = key };
        foreach (var forged in (string[])[
            Jws.Sign(Header(kid), payload, stranger),
            Jws.Sign(Header("a-key-of-nobody"), payload, OurKey),
            Jws.Unsigned(Header(kid, "none"), payload),
            Jws.SignWithText(Header(kid, "HS256"), payload, OurKey.ExportSubjectPublicKeyInfo()), // the public key, taken for a secret
            Jws.Sign(Header(kid, type: "JWT"), payload, OurKey),
            Jws.Sign(Header(kid, type: address == "payments" ? "payment-question+jwt" : "pain.001.001.09+jwt"), payload, OurKey), // it is meant for the other door
            Jws.Sign(Header(kid, type: "pain.002.001.10+jwt"), payload, OurKey),
            "nonsense",
            "only.looks.right",
            ""])
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, token, address, forged));
        }

        await NothingHappenedAsync(client, address, payment);
        Assert.Equal(HttpStatusCode.OK, await StatusOfRightAsync());

        async Task<HttpStatusCode> StatusOfRightAsync() => (await SendAsync(client, token, address, kind, message)).Http;
    }

    /// <summary>A number that was used once can't carry another order, and somebody who recorded one can't pay with it again.</summary>
    [Fact]
    public async Task An_order_that_is_sent_again_as_it_was_gets_its_first_answer_and_its_number_carries_no_other()
    {
        using var client = Server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        var payload = PayloadOf(payment.Text);
        var signed = await SignAsync(Orders, payload);
        Assert.Equal(HttpStatusCode.OK, await StatusOfSignedAsync(signed, payload));
        Assert.Equal(HttpStatusCode.OK, await StatusOfSignedAsync(signed, payload));

        payload["message"] = (payment with { Reference = $"{Guid.NewGuid():N}" }).Text;

        Assert.Equal(HttpStatusCode.BadRequest, await StatusOfAsync(client, payer.Token, "payments", await SignAsync(Orders, payload)));
        Assert.Equal(249_900m, await BalanceAsync(payer.Account));

        async Task<HttpStatusCode> StatusOfSignedAsync(string jwt, Dictionary<string, object?> its) => (await SendSignedAsync(client, payer.Token, "payments", jwt, $"{its["jti"]}")).Http;
    }

    private async Task<(string Token, string Kind, Payment Payment, string Message)> PrepareAsync(HttpClient client, string address)
    {
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        return address switch
        {
            "payments" => (payer.Token, Orders, payment, payment.Text),
            "payment-status" => ((await OwnTokenAsync(client)).Token!, Questions, payment, payment.Question("jasmine")),
            _ => ((await OwnTokenAsync(client, address)).Token!, AccountNameTests.Asks, payment, AccountNameTests.QuestionAbout(payment.To)),
        };
    }

    private async Task NothingHappenedAsync(HttpClient client, string address, Payment payment)
    {
        if (address == "payments")
        {
            Assert.False((await AskAsync(client, payment)).IsKnown);
            Assert.Equal(250_000m, await BalanceAsync(payment.From));
        }
    }
}
