using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using BankMessages;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Money that a bank says has moved in one of its accounts. Everything in it is text, so that a test can also write what a bank should never
/// write.
/// </summary>
/// <param name="Reference">Payzo's own (<c>EndToEndId</c>).</param>
/// <param name="Bank">The bank that speaks.</param>
/// <param name="Way"><c>CRDT</c> is into the account, and <c>DBIT</c> out of it.</param>
/// <param name="Line">The bank's own reference for it.</param>
/// <param name="WhyBack">One of ISO's reasons, if the money came back.</param>
internal sealed record Moved(string Reference, string Uetr, string Bank, string Account, string Amount, string Way, string Line, string Currency = "SYP", string? WhyBack = null);

/// <summary>
/// What a bank tells Payzo by itself, put together by hand, so that a mistake of ours can't hide on both sides.
/// </summary>
internal static class BankNews
{
    public const string MoneyMoved = "camt.054.001.08";
    public const string Status = "pain.002.001.10";

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>The money is in the recipient's account.</summary>
    public static async Task<Moved> ArrivedAsync(this Stage stage, PayzoServer server, Guid payment, Person recipient, string bank = "cloud", long amount = 75_000) =>
        new(
            $"{payment:N}", await stage.ReadAsync(payment, "uetr"), bank, recipient.AccountNumber, Lira(amount), "CRDT",
            await server.AskAsync($"select replace(arrival_id::text, '-', '') from core.bookings where reference = '{payment:N}'", "test_bank_core") is { Length: > 0 } line ? line : $"{Guid.NewGuid():N}");

    /// <summary>The newest part of the money that is back in the payer's account.</summary>
    public static async Task<Moved> CameBackAsync(this Stage stage, PayzoServer server, Guid payment, Person payer, string bank = "jasmine")
    {
        var line = (await server.AskAsync(
            $"select replace(id::text, '-', '') || ' ' || amount || ' ' || reason from core.returns where reference = '{payment:N}' order by booked_at desc, id desc limit 1", "test_bank_core")).Split(' ');
        return new($"{payment:N}", await stage.ReadAsync(payment, "uetr"), bank, payer.AccountNumber, line[1], "CRDT", line[0], WhyBack: line[2]);
    }

    /// <summary>The <c>camt.054</c> about it.</summary>
    public static string Write(params Moved[] lines) =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:{MoneyMoved}"><BkToCstmrDbtCdtNtfctn><GrpHdr><MsgId>{Guid.NewGuid():N}</MsgId><CreDtTm>2026-12-28T12:00:00Z</CreDtTm></GrpHdr><Ntfctn><Id>1</Id><Acct><Id><Othr><Id>{lines[0].Account}</Id></Othr></Id><Svcr><FinInstnId><Othr><Id>{lines[0].Bank}</Id></Othr></FinInstnId></Svcr></Acct>{string.Concat(lines.Select(Entry))}</Ntfctn></BkToCstmrDbtCdtNtfctn></Document>
        """;

    private static string Entry(Moved line) =>
        $"""
        <Ntry><Amt Ccy="{line.Currency}">{line.Amount}</Amt><CdtDbtInd>{line.Way}</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><AcctSvcrRef>{line.Line}</AcctSvcrRef><BkTxCd><Prtry><Cd>transfer</Cd></Prtry></BkTxCd><NtryDtls><TxDtls><Refs><EndToEndId>{line.Reference}</EndToEndId><UETR>{line.Uetr}</UETR></Refs>{(line.WhyBack is null ? "" : $"<RtrInf><Rsn><Cd>{line.WhyBack}</Cd></Rsn></RtrInf>")}</TxDtls></NtryDtls></Ntry>
        """;

    /// <summary>The <c>pain.002</c> with which the payer's bank says how a payment stands.</summary>
    public static async Task<string> StatusOfAsync(this Stage stage, Guid payment, Person payer, Person recipient, string status, string from = "jasmine", string to = "cloud", string amount = "750.00", string? uetr = null) =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:{Status}"><CstmrPmtStsRpt><GrpHdr><MsgId>{Guid.NewGuid():N}</MsgId><CreDtTm>2026-12-28T12:00:00Z</CreDtTm></GrpHdr><OrgnlGrpInfAndSts><OrgnlMsgId>1</OrgnlMsgId><OrgnlMsgNmId>pain.001.001.09</OrgnlMsgNmId></OrgnlGrpInfAndSts><OrgnlPmtInfAndSts><OrgnlPmtInfId>{payment:N}</OrgnlPmtInfId><TxInfAndSts><OrgnlEndToEndId>{payment:N}</OrgnlEndToEndId><OrgnlUETR>{uetr ?? await stage.ReadAsync(payment, "uetr")}</OrgnlUETR><TxSts>{status}</TxSts><OrgnlTxRef><Amt><InstdAmt Ccy="SYP">{amount}</InstdAmt></Amt><DbtrAcct><Id><Othr><Id>{payer.AccountNumber}</Id></Othr></Id></DbtrAcct><DbtrAgt><FinInstnId><Othr><Id>{from}</Id></Othr></FinInstnId></DbtrAgt><CdtrAgt><FinInstnId><Othr><Id>{to}</Id></Othr></FinInstnId></CdtrAgt><CdtrAcct><Id><Othr><Id>{recipient.AccountNumber}</Id></Othr></Id></CdtrAcct></OrgnlTxRef></TxInfAndSts></OrgnlPmtInfAndSts></CstmrPmtStsRpt></Document>
        """;

    /// <summary>Puts a text into the envelope of the bank, and signs it.</summary>
    /// <param name="sender">What the bank calls itself.</param>
    /// <param name="change">Changes what stands on the envelope: its header, and the claims beside the text.</param>
    public static string Sign(
        ECDsa key, string sender, DateTimeOffset now, string kind, string text, string? number = null, Action<Dictionary<string, object>, Dictionary<string, object>>? change = null)
    {
        var header = new Dictionary<string, object> { ["alg"] = "ES256", ["kid"] = MessageKeys.Of(key).KeyId, ["typ"] = $"{kind}+jwt" };
        var claims = new Dictionary<string, object>
        {
            ["iss"] = sender,
            ["aud"] = "payzo",
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
            ["jti"] = number ?? $"{Guid.NewGuid():N}",
            ["message"] = text,
        };
        change?.Invoke(header, claims);
        return Jws.Sign(header, claims, key);
    }

    /// <summary>The same with the key and the name of the test bank, now.</summary>
    public static string Sign(this Stage stage, PayzoServer server, string kind, string text, string? number = null, Action<Dictionary<string, object>, Dictionary<string, object>>? change = null) =>
        Sign(stage.Messenger.BankKey, server.Bank.Address.AbsoluteUri, stage.Clock.GetUtcNow(), kind, text, number, change);

    /// <summary>Brings a message to the door for banks.</summary>
    /// <param name="from">The address on the internet from which it comes. By itself it is one of our own network.</param>
    public static async Task<Told> TellAsync(this HttpClient payzo, string jwt, string connection = "test-banks", string? from = null, string type = "application/jwt")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/bank-messages/{connection}") { Content = new StringContent(jwt, new MediaTypeHeaderValue(type)) };
        if (from is not null)
        {
            request.Headers.Add("X-Forwarded-For", from);
        }

        using var answer = await payzo.SendAsync(request, Cancelled);
        var said = await answer.Content.ReadAsStringAsync(Cancelled);
        return new(answer.StatusCode, said, answer.Headers.RetryAfter?.Delta);
    }

    /// <summary>The number that a message has, to find it among those that are kept.</summary>
    public static string NumberOf(string jwt) => JsonElement.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(jwt.Split('.')[1])).GetProperty("jti").GetString()!;

    /// <summary>What was kept of a message: why people have to look at it, and which payment it names. "nothing" if it isn't there.</summary>
    public static async Task<string> KeptOfAsync(this Stage stage, string jwt) =>
        await stage.AskAsync($"select concat_ws(' ', coalesce(report, 'fits'), payment_id) from banks.kept_messages where number = '{NumberOf(jwt)}'") is { Length: > 0 } row ? row : "nothing";

    /// <summary>
    /// Lets some time pass, and takes care of the payment whenever Payzo wants to, as its own loop would.
    /// </summary>
    /// <param name="bank">Only the questions to this one count, or those to both.</param>
    /// <returns>How often a bank was asked meanwhile.</returns>
    public static async Task<int> AskedForAsync(this Stage stage, Guid payment, TimeSpan time, string? bank = null)
    {
        var (before, ends, turns) = (Asked(), stage.Clock.GetUtcNow() + time, 0);
        while (await stage.AskAsync($"select state in ('sending', 'checking', 'settled') or told_at is not null from payments.payments where id = '{payment}'") == "True"
            && await stage.NextAsync(payment) is var next && next < ends)
        {
            Assert.True(++turns <= 200, $"Payzo takes care of this payment all the time: {turns} times until {next:O}."); // or this would go on for hours
            await stage.TurnAsync(payment, next > stage.Clock.GetUtcNow() ? next - stage.Clock.GetUtcNow() : TimeSpan.Zero);
        }

        stage.Clock.Advance(ends - stage.Clock.GetUtcNow());
        return Asked() - before;

        int Asked() => stage.Messenger.AllQuestions.Count(question => bank is null || PaymentQuestion.Read(question).Bank == bank);
    }

    private static string Lira(long hundredths) => (hundredths / 100m).ToString("0.00", CultureInfo.InvariantCulture);
}

/// <param name="Said">What the bank reads. It is empty if its message was taken.</param>
/// <param name="ComesAgainAfter">When the bank can try again, if Payzo says so.</param>
internal sealed record Told(HttpStatusCode Status, string Said, TimeSpan? ComesAgainAfter)
{
    /// <summary>The name of the problem, without its address.</summary>
    public string? Problem => Said.Length == 0 || JsonElement.Parse(Said).TryGetProperty("type", out var type) is false ? null : type.GetString()!.Split('/')[^1];
}
