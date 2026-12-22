using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The bank's side of a payment: what the gateway does with an order, what it answers, and the rules of ADR 0004 that Payzo
/// relies on. These tests write every message by hand.
/// </summary>
public sealed class PaymentGatewayTests(PayzoServer server)
{
    private const string Orders = "pain.001.001.09";
    private const string Questions = "payment-question";

    private static readonly ECDsa OurKey = X509Certificate2.CreateFromPem(PayzoServer.BankMessages, PayzoServer.BankMessages).GetECDsaPrivateKey()!;

    [Fact]
    public async Task An_order_moves_the_money_and_the_answer_says_what_was_booked()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync("cloud"), "1250.50", ToBank: "cloud");

        var ordered = await OrderAsync(client, payer.Token, payment);
        var asked = await AskAsync(client, payment);

        Assert.Equal(("ACCC", null), (ordered.Status, ordered.Reason));
        Assert.Equal(("ACCC", null), (asked.Status, asked.Reason));
        Assert.Equal((248_749.50m, 251_250.50m), (await BalanceAsync(payer.Account), await BalanceAsync(payment.To, "cloud")));
        foreach (var part in (string[])[
            $"<OrgnlEndToEndId>{payment.Reference}</OrgnlEndToEndId>", $"<OrgnlUETR>{payment.Uetr}</OrgnlUETR>", """<InstdAmt Ccy="SYP">1250.50</InstdAmt>""",
            $"<Id>{payment.From}</Id>", $"<Id>{payment.To}</Id>"])
        {
            Assert.Contains(part, ordered.StatusText, StringComparison.Ordinal);
            Assert.Contains(part, asked.StatusText, StringComparison.Ordinal);
        }

        // The payer's bank speaks of the payer's account, and the recipient's bank of the recipient's.
        Assert.Contains($"""<Amt Ccy="SYP">1250.50</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts>""", asked.Lines, StringComparison.Ordinal);
        Assert.Contains($"<EndToEndId>{payment.Reference}</EndToEndId><UETR>{payment.Uetr}</UETR>", asked.Lines, StringComparison.Ordinal);
        Assert.DoesNotContain(payment.To, asked.Lines!, StringComparison.Ordinal);
        var there = await AskAsync(client, payment, bank: "cloud");
        Assert.Null(there.Status);
        Assert.Contains($"""<Amt Ccy="SYP">1250.50</Amt><CdtDbtInd>CRDT</CdtDbtInd>""", there.Lines, StringComparison.Ordinal);
        Assert.DoesNotContain(payment.From, there.Lines!, StringComparison.Ordinal);
        Assert.NotEqual(ReferenceIn(asked.Lines!), ReferenceIn(there.Lines!));
        Assert.Equal(ReferenceIn(asked.Lines!), ReferenceIn((await AskAsync(client, payment)).Lines!)); // the same each time
    }

    /// <summary>Rule 1. A repeat has a new number, new dates and a new envelope.</summary>
    [Fact]
    public async Task The_same_payment_again_moves_no_money_and_another_one_under_its_name_is_refused()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => OrderAsync(client, payer.Token, payment)));

        Assert.All(answers, answer => Assert.Equal(("ACCC", null), (answer.Status, answer.Reason)));
        Assert.Equal((249_900m, 250_100m), (await BalanceAsync(payer.Account), await BalanceAsync(payment.To)));
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment with { Amount = "100.0" })).Status); // the same amount

        foreach (var other in (Payment[])[
            payment with { Amount = "100.01" }, payment with { To = await OpenAsync() }, payment with { ToBank = "cloud", To = await OpenAsync("cloud") }, payment with { Uetr = Guid.NewGuid() }])
        {
            Assert.Equal(("RJCT", "DU04"), Said(await OrderAsync(client, payer.Token, other)));
        }

        Assert.Equal("ACCC", (await AskAsync(client, payment)).Status); // which says nothing about the first one
        Assert.Equal((249_900m, 250_100m), (await BalanceAsync(payer.Account), await BalanceAsync(payment.To)));
    }

    /// <summary>Rule 6. The person was told that no money left, and may have paid in another way by now.</summary>
    [Fact]
    public async Task What_was_refused_stays_refused_also_when_there_is_enough_money_later()
    {
        using var client = server.Bank.NewClient(Ours);
        var (payer, rich) = (await LinkAsync(client), await LinkAsync(client));
        var payment = new Payment(payer.Account, rich.Account, "250000.01");

        Assert.Equal(("RJCT", "AM04"), Said(await OrderAsync(client, payer.Token, payment)));
        Assert.Equal("ACCC", (await OrderAsync(client, rich.Token, new Payment(rich.Account, payer.Account, "1000.00"))).Status);

        Assert.Equal(("RJCT", "AM04"), Said(await OrderAsync(client, payer.Token, payment)));
        var asked = await AskAsync(client, payment);
        Assert.Equal(("RJCT", "AM04"), Said(asked));
        Assert.DoesNotContain("<Ntry>", asked.Lines!, StringComparison.Ordinal);
        Assert.Equal(251_000m, await BalanceAsync(payer.Account));

        // Now there is enough, but it is more than the bank lets its gateway move from one account in a day.
        Assert.Equal(("RJCT", "AM14"), Said(await OrderAsync(client, payer.Token, new Payment(payer.Account, rich.Account, "250000.01"))));
        Assert.Equal(("RJCT", "AC03"), Said(await OrderAsync(client, payer.Token, new Payment(payer.Account, "000", "1.00"))));
        Assert.Equal(251_000m, await BalanceAsync(payer.Account));
    }

    /// <summary>
    /// Rules 2 and 3. The gateway stops at the worst moment: it has the order, and nobody knows what the core system did.
    /// </summary>
    [Fact]
    public async Task An_order_is_known_before_anything_happens_and_ends_when_it_has_run_out()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var bank = BankWithCore(clock, right => new StopsBefore(right));
        using var client = bank.NewClient(Ours);
        var payer = await LinkAtServerAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");

        Assert.Equal(HttpStatusCode.InternalServerError, (await OrderAsync(client, payer.Token, payment, clock)).Http);
        Assert.Equal(("PDNG", null), Said(await AskAsync(client, payment, clock: clock)));

        // The message counts for five minutes, and the core system may need a little longer for what it has begun.
        clock.Advance(TimeSpan.FromMinutes(6) - TimeSpan.FromSeconds(1));
        Assert.Equal(("PDNG", null), Said(await AskAsync(client, payment, clock: clock)));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(("RJCT", "TM01"), Said(await AskAsync(client, payment, clock: clock)));

        // From now on it is over, also at a gateway that works.
        await using var repaired = server.Bank.Another(clock, settings: server.Bank.ItsName);
        using var again = repaired.NewClient(Ours);
        Assert.Equal(("RJCT", "TM01"), Said(await OrderAsync(again, (await RenewAsync(again, payer)).Token, payment, clock)));
        Assert.Equal(250_000m, await BalanceAsync(payer.Account));
    }

    [Fact]
    public async Task What_the_core_system_has_booked_counts_also_if_the_gateway_never_heard_of_it()
    {
        await using var bank = BankWithCore(clock: null, right => new StopsAfter(right));
        using var client = bank.NewClient(Ours);
        var payer = await LinkAtServerAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");

        Assert.Equal(HttpStatusCode.InternalServerError, (await OrderAsync(client, payer.Token, payment)).Http);

        var asked = await AskAsync(client, payment);
        Assert.Equal(("ACCC", null), Said(asked));
        Assert.Contains("<Ntry>", asked.Lines!, StringComparison.Ordinal);
        Assert.Equal(249_900m, await BalanceAsync(payer.Account));
    }

    [Fact]
    public async Task After_the_link_has_ended_a_known_payment_gets_its_answer_and_a_new_one_none()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);
        await server.AskAsync($"delete from core.links where account_number = '{payer.Account}'", "test_bank_core");

        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);
        Assert.Equal("ACCC", (await AskAsync(client, payment)).Status);
        var another = payment with { Reference = $"{Guid.NewGuid():N}" };
        Assert.Equal(HttpStatusCode.Forbidden, (await OrderAsync(client, payer.Token, another)).Http);
        Assert.False((await AskAsync(client, another)).IsKnown); // it left nothing behind
        Assert.Equal(249_900m, await BalanceAsync(payer.Account));
    }

    [Fact]
    public async Task Nobody_pays_from_an_account_without_the_token_for_exactly_that_one()
    {
        using var client = server.Bank.NewClient(Ours);
        var (payer, thief) = (await LinkAsync(client), await LinkAsync(client));
        var payment = new Payment(payer.Account, thief.Account, "100.00");

        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(client, thief.Token, payment)).Http);
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(client, payer.Token, payment with { FromBank = "cloud" })).Http);
        Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(client, "nonsense", payment)).Http);
        foreach (var certificate in (X509Certificate2?[])[null, X509Certificate2.CreateFromPem(Stranger, Stranger)])
        {
            using var stolen = server.Bank.NewClient(certificate);
            Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(stolen, payer.Token, payment)).Http);
        }

        var (_, onlyLooking) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("scope", "openid offline_access account")));
        Assert.Equal(HttpStatusCode.Forbidden, (await OrderAsync(client, onlyLooking.Access!, payment)).Http);
        Assert.Equal(250_000m, await BalanceAsync(payer.Account));
        Assert.False((await AskAsync(client, payment)).IsKnown);
    }

    [Theory]
    [InlineData("<InstdAmt Ccy=\"SYP\">100.00</InstdAmt>", "<InstdAmt Ccy=\"SYP\">0</InstdAmt>")]
    [InlineData("<InstdAmt Ccy=\"SYP\">100.00</InstdAmt>", "<InstdAmt Ccy=\"SYP\">100.001</InstdAmt>")]
    [InlineData("<InstdAmt Ccy=\"SYP\">100.00</InstdAmt>", "<InstdAmt Ccy=\"SYP\">-100.00</InstdAmt>")]
    [InlineData("<PmtMtd>TRF</PmtMtd>", "<PmtMtd>CHK</PmtMtd>")]
    [InlineData("<CdtrAgt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></CdtrAgt>", "")]
    [InlineData("<UETR>", "<UETR>x")]
    [InlineData("</CdtTrfTxInf>", "</CdtTrfTxInf><CdtTrfTxInf><PmtId><EndToEndId>b</EndToEndId></PmtId><Amt><InstdAmt Ccy=\"SYP\">1</InstdAmt></Amt></CdtTrfTxInf>")]
    [InlineData("<Document", "<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///etc/passwd\">]><Document")]
    public async Task An_order_that_is_no_single_payment_is_refused(string part, string instead)
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        Assert.Contains(part, payment.Text, StringComparison.Ordinal);

        var answer = await SendAsync(client, payer.Token, "payments", Orders, payment.Text.Replace(part, instead, StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.BadRequest, answer.Http);
        Assert.False((await AskAsync(client, payment)).IsKnown);
        Assert.Equal(250_000m, await BalanceAsync(payer.Account));
    }

    /// <summary>The bank's own token for a partner stands for no person, so it opens nothing about one.</summary>
    [Fact]
    public async Task The_partners_own_token_opens_nothing_but_the_question_how_a_payment_stands()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var own = (await OwnTokenAsync(client)).Token!;

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Get, "userinfo", own));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Post, "phone-match", own));
        Assert.Equal(HttpStatusCode.Forbidden, (await OrderAsync(client, own, new Payment(payer.Account, await OpenAsync(), "1.00"))).Http);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, own, "balance", "camt.060.001.05", "anything")).Http);
        Assert.Equal(250_000m, await BalanceAsync(payer.Account));

        // And a person's token doesn't open that question.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, payer.Token, "payment-status", Questions, "anything")).Http);

        // It ends without taking a link with it.
        using var form = Form(("client_id", "payzo"), ("token", own));
        using var revoked = await client.PostAsync("revoke", form, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("payments")]
    [InlineData("fees")]
    [InlineData("openid")]
    [InlineData("payment-status account")]
    [InlineData("payment-status payments")]
    [InlineData(null)]
    public async Task Without_a_person_a_partner_gets_no_other_permission(string? scope)
    {
        using var client = server.Bank.NewClient(Ours);

        Assert.Equal(("invalid_scope", null), await OwnTokenAsync(client, scope));
    }

    [Fact]
    public async Task The_partners_own_token_belongs_to_its_certificate()
    {
        using var client = server.Bank.NewClient(Ours);
        var own = (await OwnTokenAsync(client)).Token!;
        var question = new Payment("1", "2", "1.00").Question("jasmine");

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, own, "payment-status", Questions, question)).Http);
        foreach (var certificate in (X509Certificate2?[])[null, X509Certificate2.CreateFromPem(Stranger, Stranger)])
        {
            using var stranger = server.Bank.NewClient(certificate);
            var (error, token) = await OwnTokenAsync(stranger);
            Assert.Contains(error, (string[])["invalid_client", "invalid_request"]); // it depends on whether there is a certificate at all
            Assert.Null(token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(stranger, own, "payment-status", Questions, question)).Http);
        }
    }

    /// <summary>Whether somebody else has paid with a reference is nothing that a partner has to know.</summary>
    [Fact]
    public async Task A_payment_of_another_partner_is_as_unknown_as_one_that_never_was()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync("cloud"), "100.00", ToBank: "cloud");
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);
        Assert.True((await AskAsync(client, payment)).IsKnown);

        await server.AskAsync($"update gateway.payment_orders set partner = 'another' where reference = '{payment.Reference}'", "test_bank_gateway");

        var never = await AskAsync(client, payment with { Reference = $"{Guid.NewGuid():N}" });
        Assert.Equal((HttpStatusCode.OK, """{"isKnown":false,"status":null,"lines":null}"""), (never.Http, never.Text));
        foreach (var bank in (string[])["jasmine", "cloud", "a-bank-that-is-not-here"])
        {
            Assert.Equal(never, await AskAsync(client, payment, bank));
        }
    }

    [Fact]
    public async Task Both_references_have_to_be_right_and_the_bank_has_to_be_one_of_the_two()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        await OrderAsync(client, payer.Token, payment);

        Assert.False((await AskAsync(client, payment with { Uetr = Guid.NewGuid() })).IsKnown);
        Assert.False((await AskAsync(client, payment, bank: "cloud")).IsKnown); // both accounts are at the other one
        Assert.True((await AskAsync(client, payment)).IsKnown);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("{}")]
    [InlineData("""{"bank":"jasmine","endToEndId":"a","uetr":"b"}""")]
    [InlineData("""{"bank":"jasmine","endToEndId":"","uetr":"8a562c67-ca16-48ba-b074-65581be6f001"}""")]
    [InlineData("""{"bank":"jasmine","endToEndId":"a\u0000b","uetr":"8a562c67-ca16-48ba-b074-65581be6f001"}""")]
    [InlineData("""{"bank":"jasmine","endToEndId":"a","uetr":"8a562c67-ca16-48ba-b074-65581be6f001","account":"111"}""")]
    [InlineData("""{"bank":"jasmine","endToEndId":null,"uetr":"8a562c67-ca16-48ba-b074-65581be6f001"}""")]
    public async Task A_question_that_makes_no_sense_is_refused(string question)
    {
        using var client = server.Bank.NewClient(Ours);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, (await OwnTokenAsync(client)).Token!, "payment-status", Questions, question)).Http);
    }

    [Fact]
    public async Task What_the_gateway_remembers_of_a_payment_is_unreadable()
    {
        using var client = server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "176543.21");
        await OrderAsync(client, payer.Token, payment);
        await AskAsync(client, payment);

        var kept = await server.AskAsync($"select row_to_json(one)::text from gateway.payment_orders one where reference = '{payment.Reference}'", "test_bank_gateway");

        Assert.Contains(payment.Reference, kept, StringComparison.Ordinal);
        foreach (var secret in (string[])[payment.From, payment.To, "176543"])
        {
            Assert.DoesNotContain(secret, kept, StringComparison.Ordinal);
        }
    }

    /// <summary>A payment as the partner writes it.</summary>
    private sealed record Payment(string From, string To, string Amount, string ToBank = "jasmine", string FromBank = "jasmine")
    {
        public string Reference { get; init; } = $"{Guid.NewGuid():N}";

        public Guid Uetr { get; init; } = Guid.NewGuid();

        /// <summary>With another number each time.</summary>
        public string Text =>
            $"""
            <Document xmlns="urn:iso:std:iso:20022:tech:xsd:pain.001.001.09"><CstmrCdtTrfInitn><GrpHdr><MsgId>{Guid.NewGuid():N}</MsgId><CreDtTm>{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</CreDtTm><NbOfTxs>1</NbOfTxs><InitgPty/></GrpHdr><PmtInf><PmtInfId>{Reference}</PmtInfId><PmtMtd>TRF</PmtMtd><ReqdExctnDt><Dt>2026-12-22</Dt></ReqdExctnDt><Dbtr/><DbtrAcct><Id><Othr><Id>{From}</Id></Othr></Id></DbtrAcct><DbtrAgt><FinInstnId><Othr><Id>{FromBank}</Id></Othr></FinInstnId></DbtrAgt><CdtTrfTxInf><PmtId><EndToEndId>{Reference}</EndToEndId><UETR>{Uetr}</UETR></PmtId><Amt><InstdAmt Ccy="SYP">{Amount}</InstdAmt></Amt><CdtrAgt><FinInstnId><Othr><Id>{ToBank}</Id></Othr></FinInstnId></CdtrAgt><CdtrAcct><Id><Othr><Id>{To}</Id></Othr></Id></CdtrAcct></CdtTrfTxInf></PmtInf></CstmrCdtTrfInitn></Document>
            """;

        public string Question(string bank) => $$"""{"bank":"{{bank}}","endToEndId":"{{Reference}}","uetr":"{{Uetr}}"}""";
    }

    /// <summary>What came back. An answer to an order has only a status.</summary>
    private sealed record BankAnswer(HttpStatusCode Http, string? Text = null, bool IsKnown = false, string? StatusText = null, string? Lines = null)
    {
        public string? Status => Between(StatusText, "<TxSts>", "</TxSts>");

        public string? Reason => Between(StatusText, "<StsRsnInf><Rsn><Cd>", "</Cd>");
    }

    private static (string? Status, string? Reason) Said(BankAnswer answer) => (answer.Status, answer.Reason);

    private static string? ReferenceIn(string lines) => Between(lines, "<AcctSvcrRef>", "</AcctSvcrRef>");

    private static string? Between(string? text, string start, string end) => text?.Split(start) is [_, var rest, ..] ? rest.Split(end)[0] : null;

    private async Task<BankAnswer> OrderAsync(HttpClient client, string token, Payment payment, TimeProvider? clock = null)
    {
        var answer = await SendAsync(client, token, "payments", Orders, payment.Text, clock);
        return answer with { StatusText = answer.Text };
    }

    private async Task<BankAnswer> AskAsync(HttpClient client, Payment payment, string bank = "jasmine", TimeProvider? clock = null)
    {
        var answer = await SendAsync(client, (await OwnTokenAsync(client)).Token!, "payment-status", Questions, payment.Question(bank), clock);
        Assert.Equal(HttpStatusCode.OK, answer.Http);
        var said = JsonElement.Parse(answer.Text!);
        return answer with { IsKnown = said.GetProperty("isKnown").GetBoolean(), StatusText = said.GetProperty("status").GetString(), Lines = said.GetProperty("lines").GetString() };
    }

    /// <summary>Signs a message as Payzo, and opens the answer with the bank's published key.</summary>
    private async Task<BankAnswer> SendAsync(HttpClient client, string token, string address, string kind, string message, TimeProvider? clock = null)
    {
        var (id, now) = ($"{Guid.NewGuid():N}", (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds());
        var kid = (await new Browser(server.Http).GetAsync("/bank-keys")).Body.GetProperty("keys")[0].GetProperty("kid").GetString();
        var signed = Jws.Sign(
            new { alg = "ES256", typ = $"{kind}+jwt", kid },
            new { iss = "payzo", aud = server.Bank.Address.AbsoluteUri, iat = now, exp = now + 300, jti = id, message },
            OurKey);
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Headers = { Authorization = new("Bearer", token) } };
        request.Content = new StringContent(signed, new MediaTypeHeaderValue("application/jwt"));
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return new(response.StatusCode);
        }

        var (_, payload) = Jws.Open(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await client.GetFromJsonAsync<JsonElement>(".well-known/jwks", TestContext.Current.CancellationToken));
        Assert.Equal(id, payload.GetProperty("in_reply_to").GetString());
        return new(response.StatusCode, payload.GetProperty("message").GetString());
    }

    private static async Task<(string? Error, string? Token)> OwnTokenAsync(HttpClient client, string? scope = "payment-status")
    {
        using var form = scope is null
            ? Form(("client_id", "payzo"), ("grant_type", "client_credentials"))
            : Form(("client_id", "payzo"), ("grant_type", "client_credentials"), ("scope", scope));
        using var response = await client.PostAsync("token", form, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (
            body.TryGetProperty("error", out var error) ? error.GetString() : null,
            body.TryGetProperty("access_token", out var token) ? token.GetString() : null);
    }

    /// <param name="Refresh">What the partner keeps.</param>
    private sealed record LinkedPayer(string Token, string Account, string Refresh);

    /// <summary>Links a new account at the first bank. Answers with a token for it, and its number.</summary>
    private async Task<LinkedPayer> LinkAsync(HttpClient client)
    {
        var number = Browser.NewNumber();
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(server.Bank, client, ("login_hint", number)));
        var account = await server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{number}'", "test_bank_core");
        return new(token.Access!, account, token.Refresh!);
    }

    /// <summary>For a copy of the bank that isn't right: what the first copy gives out counts there too.</summary>
    private async Task<LinkedPayer> LinkAtServerAsync()
    {
        using var client = server.Bank.NewClient(Ours);
        return await LinkAsync(client);
    }

    private static async Task<LinkedPayer> RenewAsync(HttpClient client, LinkedPayer payer)
    {
        var (_, token) = await AskForTokenAsync(client, refreshToken: payer.Refresh);
        return payer with { Token = token.Access! };
    }

    private async Task<string> OpenAsync(string bank = "jasmine") =>
        (await server.Bank.AtTheCounterAsync(counter => counter.OpenAsync(bank, Browser.NewNumber(), TestContext.Current.CancellationToken)))!.Number;

    private async Task<decimal> BalanceAsync(string account, string bank = "jasmine")
    {
        var link = await server.Bank.AtTheCounterAsync(counter => counter.LinkAsync(bank, account, TestContext.Current.CancellationToken));
        return (await server.Bank.AskCoreAsync(core => core.ReadBalanceAsync(link, TestContext.Current.CancellationToken), bank))!.Amount;
    }

    private TestBankServer BankWithCore(TimeProvider? clock, Func<ICoreSystem, ICoreSystem> core) => server.Bank.Another(
        clock,
        services => services.AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) => core(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"))),
        server.Bank.ItsName);

    /// <summary>The program ends right before the core system hears of an order.</summary>
    private sealed class StopsBefore(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => throw new InvalidOperationException("The power is out.");
    }

    /// <summary>The program ends right after the core system has moved the money.</summary>
    private sealed class StopsAfter(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
        {
            await base.BookAsync(order, cancellationToken);
            throw new InvalidOperationException("The power is out.");
        }
    }
}
