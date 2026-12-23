using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// For tests of the bank's side of a payment. It writes and signs every message by hand, so that a mistake in our own
/// messages can't hide.
/// </summary>
public abstract class PaymentsByHand(PayzoServer server)
{
    private protected PayzoServer Server { get; } = server;

    /// <summary>The bank to which the messages go. A test with a copy that has a name of its own puts that one here.</summary>
    private protected TestBankServer Bank { get; set; } = server.Bank;

    private protected const string Orders = "pain.001.001.09";
    private protected const string Questions = "payment-question";

    private protected static readonly ECDsa OurKey = X509Certificate2.CreateFromPem(PayzoServer.BankMessages, PayzoServer.BankMessages).GetECDsaPrivateKey()!;

    private string? _keyId;

    /// <summary>A payment as the partner writes it.</summary>
    private protected sealed record Payment(string From, string To, string Amount, string ToBank = "jasmine", string FromBank = "jasmine")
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
    private protected sealed record BankAnswer(HttpStatusCode Http, string? Text = null, bool IsKnown = false, string? StatusText = null, string? Lines = null)
    {
        public string? Status => Between(StatusText, "<TxSts>", "</TxSts>");

        public string? Reason => Between(StatusText, "<StsRsnInf><Rsn><Cd>", "</Cd>");
    }

    private protected static (string? Status, string? Reason) Said(BankAnswer answer) => (answer.Status, answer.Reason);

    private protected static string? ReferenceIn(string lines) => Between(lines, "<AcctSvcrRef>", "</AcctSvcrRef>");

    private protected static string? Between(string? text, string start, string end) => text?.Split(start) is [_, var rest, ..] ? rest.Split(end)[0] : null;

    private protected async Task<BankAnswer> OrderAsync(
        HttpClient client, string token, Payment payment, TimeProvider? clock = null, string partner = "payzo", CancellationToken? cancellationToken = null)
    {
        var answer = await SendAsync(client, token, "payments", Orders, payment.Text, clock, partner, cancellationToken);
        return answer with { StatusText = answer.Text };
    }

    private protected async Task<BankAnswer> AskAsync(HttpClient client, Payment payment, string bank = "jasmine", TimeProvider? clock = null, string partner = "payzo")
    {
        var answer = await SendAsync(client, (await OwnTokenAsync(client, partner: partner)).Token!, "payment-status", Questions, payment.Question(bank), clock, partner);
        Assert.Equal(HttpStatusCode.OK, answer.Http);
        var said = JsonElement.Parse(answer.Text!);
        return answer with { IsKnown = said.GetProperty("isKnown").GetBoolean(), StatusText = said.GetProperty("status").GetString(), Lines = said.GetProperty("lines").GetString() };
    }

    /// <summary>Signs a message as Payzo, and opens the answer with the bank's published key.</summary>
    /// <param name="cancellationToken">Whoever stops this hangs up while the bank is still at it.</param>
    private protected async Task<BankAnswer> SendAsync(
        HttpClient client, string token, string address, string kind, string message, TimeProvider? clock = null, string partner = "payzo", CancellationToken? cancellationToken = null)
    {
        var payload = PayloadOf(message, clock, partner);
        return await SendSignedAsync(client, token, address, await SignAsync(kind, payload), $"{payload["jti"]}", cancellationToken);
    }

    /// <summary>What is inside of the envelope. A test changes what it wants to be wrong.</summary>
    private protected Dictionary<string, object?> PayloadOf(string message, TimeProvider? clock = null, string partner = "payzo")
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
        return new()
        {
            ["iss"] = partner,
            ["aud"] = Bank.Address.AbsoluteUri,
            ["iat"] = now,
            ["exp"] = now + 300,
            ["jti"] = $"{Guid.NewGuid():N}",
            ["message"] = message,
        };
    }

    private protected async Task<string> SignAsync(string kind, Dictionary<string, object?> payload) =>
        Jws.Sign(new { alg = "ES256", typ = $"{kind}+jwt", kid = await OurKeyIdAsync() }, payload.Where(claim => claim.Value is not null).ToDictionary(), OurKey);

    private protected async Task<string> OurKeyIdAsync() =>
        _keyId ??= (await new Browser(Server.Http).GetAsync("/bank-keys")).Body.GetProperty("keys")[0].GetProperty("kid").GetString()!;

    /// <param name="id">The number of the message. The answer has to name it.</param>
    private protected static async Task<BankAnswer> SendSignedAsync(
        HttpClient client, string token, string address, string signed, string id, CancellationToken? cancellationToken = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Headers = { Authorization = new("Bearer", token) } };
        request.Content = new StringContent(signed, new MediaTypeHeaderValue("application/jwt"));
        using var response = await client.SendAsync(request, cancellationToken ?? TestContext.Current.CancellationToken);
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

    /// <summary>For what the bank should refuse, whatever it is.</summary>
    private protected static async Task<HttpStatusCode> StatusOfAsync(HttpClient client, string token, string address, string signed) =>
        (await SendSignedAsync(client, token, address, signed, "")).Http;

    private protected static async Task<(string? Error, string? Token)> OwnTokenAsync(HttpClient client, string? scope = "payment-status", string partner = "payzo")
    {
        using var form = scope is null
            ? Form(("client_id", partner), ("grant_type", "client_credentials"))
            : Form(("client_id", partner), ("grant_type", "client_credentials"), ("scope", scope));
        using var response = await client.PostAsync("token", form, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (
            body.TryGetProperty("error", out var error) ? error.GetString() : null,
            body.TryGetProperty("access_token", out var token) ? token.GetString() : null);
    }

    /// <param name="Refresh">What the partner keeps.</param>
    private protected sealed record LinkedPayer(string Token, string Account, string Refresh);

    /// <summary>Links a new account at the first bank. Answers with a token for it, and its number.</summary>
    private protected async Task<LinkedPayer> LinkAsync(HttpClient client, string partner = "payzo")
    {
        var number = Browser.NewNumber();
        var (_, token) = await AskForTokenAsync(client, await GetCodeAsync(Bank, client, ("login_hint", number), ("client_id", partner)), partner: partner);
        var account = await Server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{number}'", "test_bank_core");
        return new(token.Access!, account, token.Refresh!);
    }

    /// <summary>For a copy of the bank that isn't right: what the first copy gives out counts there too.</summary>
    private protected async Task<LinkedPayer> LinkAtServerAsync()
    {
        using var client = Server.Bank.NewClient(Ours);
        return await LinkAsync(client);
    }

    private protected static async Task<LinkedPayer> RenewAsync(HttpClient client, LinkedPayer payer)
    {
        var (_, token) = await AskForTokenAsync(client, refreshToken: payer.Refresh);
        return payer with { Token = token.Access! };
    }

    private protected async Task<string> OpenAsync(string bank = "jasmine") =>
        (await Server.Bank.AtTheCounterAsync(counter => counter.OpenAsync(bank, Browser.NewNumber(), TestContext.Current.CancellationToken)))!.Number;

    private protected async Task<decimal> BalanceAsync(string account, string bank = "jasmine")
    {
        var link = await Server.Bank.AtTheCounterAsync(counter => counter.LinkAsync(bank, account, TestContext.Current.CancellationToken));
        return (await Server.Bank.AskCoreAsync(core => core.ReadBalanceAsync(link, TestContext.Current.CancellationToken), bank))!.Amount;
    }

    private protected TestBankServer BankWithCore(TimeProvider? clock, Func<ICoreSystem, ICoreSystem> core) => Server.Bank.Another(
        clock,
        services => services.AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) => core(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"))),
        Server.Bank.ItsName);
}
