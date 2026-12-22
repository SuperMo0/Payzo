using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankGateway.CoreSystem;
using Payzo.Server.Tests.Accounts;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>What the gateway answers to signed questions, and which ones it refuses.</summary>
public sealed class SignedQuestionTests(PayzoServer server)
{
    private const string AccountPlace = "<Othr><Id>";

    private static readonly ECDsa OurKey = KeyIn(PayzoServer.BankMessages);

    [Fact]
    public async Task A_signed_question_gets_a_signed_answer_in_ISO_20022()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var question = await QuestionAsync(account);

        var (status, answer) = await AskAsync(client, token, question.Jwt);

        Assert.Equal(HttpStatusCode.OK, status);
        var (header, payload) = Jws.Open(answer, await client.GetFromJsonAsync<JsonElement>(".well-known/jwks", TestContext.Current.CancellationToken));
        Assert.Equal(("ES256", "camt.052.001.08+jwt"), (header.GetProperty("alg").GetString(), header.GetProperty("typ").GetString()));
        Assert.Equal(server.Bank.Address.AbsoluteUri, payload.GetProperty("iss").GetString());
        Assert.Equal("payzo", payload.GetProperty("aud").GetString());
        Assert.Equal(question.Id, payload.GetProperty("in_reply_to").GetString());
        Assert.Equal(300, payload.GetProperty("exp").GetInt64() - payload.GetProperty("iat").GetInt64());
        var message = payload.GetProperty("message").GetString();
        Assert.Contains("""<Amt Ccy="SYP">250000.00</Amt><CdtDbtInd>CRDT</CdtDbtInd>""", message, StringComparison.Ordinal);
        Assert.Contains($"{AccountPlace}{account}<", message, StringComparison.Ordinal);
    }

    /// <summary>The answer before could have got lost. And whoever recorded a question learns nothing new with it.</summary>
    [Fact]
    public async Task The_same_question_again_gets_the_first_answer_again()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var question = await QuestionAsync(account);
        var (_, first) = await AskAsync(client, token, question.Jwt);
        await SpendAsync(account, 1_000);

        var (_, again) = await AskAsync(client, token, question.Jwt);
        var (_, another) = await AskAsync(client, token, (await QuestionAsync(account)).Jwt);

        Assert.Equal(first, again);
        Assert.Contains(">249000.00<", MessageIn(another), StringComparison.Ordinal);

        var kept = await server.AskAsync($"select answer from gateway.given_answers where question_id = '{question.Id}'", "test_bank_gateway");
        Assert.DoesNotContain(first[..20], kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Many_copies_of_a_question_at_the_same_moment_get_one_answer()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var question = await QuestionAsync(account);

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AskAsync(client, token, question.Jwt)));

        Assert.Equal((HttpStatusCode.OK, answers[0].Text), Assert.Single(answers.Distinct()));
    }

    [Fact]
    public async Task A_number_that_was_used_before_cannot_carry_another_question()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var question = await QuestionAsync(account);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, token, question.Jwt)).Status);

        var other = await QuestionAsync(account, ("jti", question.Id), ("exp", DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 200));

        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(client, token, other.Jwt)).Status);
    }

    /// <summary>What can be wrong with an envelope, for each door of the gateway. Whole numbers are seconds from now.</summary>
    public static TheoryData<string, object?> WrongEnvelopes => new()
    {
        { "iss", "another-partner" },
        { "aud", "https://another-bank.example/" },
        { "exp", 0L },
        { "exp", 100_000L }, // counts for too long
        { "exp", null },
        { "iat", 60L }, // from the future
        { "iat", null },
        { "jti", null },
        { "jti", "a-number-with-65-characters-is-one-longer-than-we-want-to-keep-it" },
        { "jti", "a\0b" }, // PostgreSQL can't store that
        { "message", null },
        { "message", "<Document/>" },
        { "in_reply_to", "a-question" },
    };

    internal static object? ValueOf(object? value) => value is long seconds ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds - (seconds == 0 ? 30 : 0) : value;

    [Theory]
    [MemberData(nameof(WrongEnvelopes))]
    public async Task A_question_whose_envelope_is_wrong_is_refused(string name, object? value)
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, token, (await QuestionAsync(account)).Jwt)).Status); // the right one works

        var question = await QuestionAsync(account, (name, ValueOf(value)));

        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(client, token, question.Jwt)).Status);
    }

    [Fact]
    public async Task A_question_that_Payzo_did_not_sign_is_refused()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var kid = await OurKeyIdAsync();
        var payload = Payload(account);

        foreach (var forged in (string[])[
            Jws.Sign(Header(kid), payload, stranger),
            Jws.Sign(Header("a-key-of-nobody"), payload, OurKey),
            Jws.Unsigned(Header(kid, "none"), payload),
            Jws.SignWithText(Header(kid, "HS256"), payload, OurKey.ExportSubjectPublicKeyInfo()), // the public key, taken for a secret
            Jws.Sign(Header(kid, type: "JWT"), payload, OurKey),
            Jws.Sign(Header(kid, type: "camt.052.001.08+jwt"), payload, OurKey),
            "nonsense",
            "only.looks.right",
            ""])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(client, token, forged)).Status);
        }

        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, token, Jws.Sign(Header(kid), payload, OurKey))).Status);
    }

    [Fact]
    public async Task Nobody_reads_the_balance_of_an_account_without_a_token_for_exactly_that_one()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var (another, _) = await LinkAsync(client);
        var question = (await QuestionAsync(account)).Jwt;

        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(client, another, question)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(client, "nonsense", question)).Status);
        foreach (var thief in (X509Certificate2?[])[null, X509Certificate2.CreateFromPem(Stranger, Stranger)])
        {
            using var stolen = server.Bank.NewClient(thief);
            Assert.Equal(HttpStatusCode.Unauthorized, (await AskAsync(stolen, token, question)).Status);
        }

        var (_, onlyPaying) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("scope", "openid offline_access payments")));
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(client, onlyPaying.Access!, question)).Status);
    }

    [Fact]
    public async Task An_answer_is_deleted_when_its_question_does_not_count_any_more()
    {
        using var client = server.Bank.NewClient(Ours);
        var (token, account) = await LinkAsync(client);
        var (old, recent) = (await QuestionAsync(account), await QuestionAsync(account));
        await AskAsync(client, token, old.Jwt);
        await AskAsync(client, token, recent.Jwt);
        await server.AskAsync($"update gateway.given_answers set forget_at = now() - interval '1 second' where question_id = '{old.Id}'", "test_bank_gateway");

        await using var bank = server.Bank.Another(); // it looks for them when it starts, and every few minutes after that

        while (await KeptAsync(old.Id) != "0")
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal("1", await KeptAsync(recent.Id));

        Task<string> KeptAsync(string id) => server.AskAsync($"select count(*) from gateway.given_answers where question_id = '{id}'", "test_bank_gateway");
    }

    [Fact]
    public async Task Both_sides_publish_only_the_public_halves_of_their_keys()
    {
        using var client = server.Bank.NewClient(Ours);

        foreach (var published in (JsonElement[])[
            await client.GetFromJsonAsync<JsonElement>(".well-known/jwks", TestContext.Current.CancellationToken),
            (await new Browser(server.Http).GetAsync("/bank-keys")).Body])
        {
            var signing = published.GetProperty("keys").EnumerateArray().Where(key => key.GetProperty("use").GetString() == "sig").ToList();
            Assert.Equal("EC", Assert.Single(signing).GetProperty("kty").GetString());
            // The names of everything private in a key (RFC 7518, sections 6.2.2, 6.3.2 and 6.4).
            Assert.All(published.GetProperty("keys").EnumerateArray(), key =>
                Assert.DoesNotContain(key.EnumerateObject(), part => part.Name is "d" or "p" or "q" or "dp" or "dq" or "qi" or "oth" or "k"));
        }
    }

    /// <summary>Links a new account. Answers with a token for it, and its number.</summary>
    private async Task<(string Token, string Account)> LinkAsync(HttpClient client)
    {
        var number = Browser.NewNumber();
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("login_hint", number)));
        var account = await server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{number}'", "test_bank_core");
        return (token.Access!, account);
    }

    private async Task SpendAsync(string account, decimal amount)
    {
        var link = await server.Bank.AtTheCounterAsync(counter => counter.LinkAsync("jasmine", account, TestContext.Current.CancellationToken));
        var booked = await server.Bank.AskCoreAsync(core => core.BookAsync(
            new("payzo", $"{Guid.NewGuid():N}", link, "jasmine", TestBank.Core.TestAccounts.TestMoney, amount, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(1)), TestContext.Current.CancellationToken));
        Assert.Equal(BookingOutcome.Booked, booked.Outcome);
    }

    private async Task<(string Id, string Jwt)> QuestionAsync(string account, params (string Name, object? Value)[] changed)
    {
        var payload = Payload(account, changed);
        return ($"{payload.GetValueOrDefault("jti")}", Jws.Sign(Header(await OurKeyIdAsync()), payload, OurKey));
    }

    private Dictionary<string, object> Payload(string account, params (string Name, object? Value)[] changed)
    {
        var (id, now) = ($"{Guid.NewGuid():N}", DateTimeOffset.UtcNow);
        var payload = new Dictionary<string, object?>
        {
            ["iss"] = "payzo",
            ["aud"] = server.Bank.Address.AbsoluteUri,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.ToUnixTimeSeconds() + 300,
            ["jti"] = id,
            ["message"] =
                $"""
                <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.060.001.05"><AcctRptgReq>
                  <GrpHdr><MsgId>{id}</MsgId><CreDtTm>{now:yyyy-MM-ddTHH:mm:ssZ}</CreDtTm></GrpHdr>
                  <RptgReq>
                    <ReqdMsgNmId>camt.052.001.08</ReqdMsgNmId>
                    <Acct><Id>{AccountPlace}{account}</Id></Othr></Id><Ccy>SYP</Ccy></Acct>
                    <AcctOwnr><Pty/></AcctOwnr>
                  </RptgReq>
                </AcctRptgReq></Document>
                """,
        };
        foreach (var (name, value) in changed)
        {
            payload[name] = value;
        }

        return payload.Where(claim => claim.Value is not null).ToDictionary(claim => claim.Key, claim => claim.Value!);
    }

    private static object Header(string kid, string algorithm = "ES256", string type = "camt.060.001.05+jwt") => new { alg = algorithm, typ = type, kid };

    private async Task<string> OurKeyIdAsync() =>
        (await new Browser(server.Http).GetAsync("/bank-keys")).Body.GetProperty("keys")[0].GetProperty("kid").GetString()!;

    private static async Task<(HttpStatusCode Status, string Text)> AskAsync(HttpClient client, string token, string question)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "balance") { Headers = { Authorization = new("Bearer", token) } };
        request.Content = new StringContent(question, new MediaTypeHeaderValue("application/jwt"));
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string MessageIn(string jwt) =>
        JsonElement.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(jwt.Split('.')[1])).GetProperty("message").GetString()!;

    private static ECDsa KeyIn(string pem) => X509Certificate2.CreateFromPem(pem, pem).GetECDsaPrivateKey()!;
}
