using System.Net;
using System.Text;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Payzo.Server.Tests.Accounts;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Whoever pays an account number wants to see whose it is. A partner asks the bank that with <c>acmt.023</c>, and the bank answers with <c>acmt.024</c>:
/// a name, or that it doesn't say the name, or that there is no such account.
/// </summary>
public sealed class AccountNameTests(PayzoServer server) : PaymentsByHand(server)
{
    private const string Address = "account-name";
    internal const string Asks = "acmt.023.001.04";
    private const string Answers = "acmt.024.001.04";

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("jasmine")]
    [InlineData("cloud")]
    public async Task The_bank_says_whose_account_a_number_is(string bank)
    {
        using var client = Bank.NewClient(Ours);
        var number = await OpenAsync(bank);
        var name = await Server.AskAsync($"select name from core.accounts join core.people on id = person_id where number = '{number}'", "test_bank_core");

        var said = await AskForNameAsync(client, number, bank);

        Assert.Equal(new Report("true", null, name, "the-question", "the-message", number, bank), said);
    }

    [Fact]
    public async Task A_number_that_nobody_has_is_another_answer_than_a_name_that_the_bank_keeps_to_itself()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var client = bank.NewClient(Ours);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        var (number, elsewhere) = (await OpenAsync(), await OpenAsync("cloud"));

        // The last one is the bank's own account, where test money comes from. Nobody can pay into that.
        foreach (var nobodys in (string[])["000", elsewhere, "TEST-MONEY"])
        {
            Assert.Equal(new Report("false", "AC01", null, "the-question", "the-message", nobodys, "jasmine"), await AskForNameAsync(client, nobodys));
        }

        await TellAsync(controls, number, """{"tellsName":false}""");

        Assert.Equal(new Report("true", null, null, "the-question", "the-message", number, "jasmine"), await AskForNameAsync(client, number));
        // Nobody else at this bank notices that.
        Assert.NotNull((await AskForNameAsync(client, await OpenAsync())).Name);
    }

    /// <summary>Whoever hears nothing must not believe that there is no such account.</summary>
    [Fact]
    public async Task A_bank_that_is_silent_about_an_account_says_nothing_about_its_name_either()
    {
        var port = TestBankServer.FreePort();
        await using var bank = Bank.Another(settings: [Bank.ItsName, ("TestBank:ControlsPort", $"{port}")]);
        using var client = bank.NewClient(Ours);
        using var controls = new HttpClient { BaseAddress = new($"http://localhost:{port}/") };
        var (number, token) = (await OpenAsync(), await TokenForNamesAsync(client));
        await TellAsync(controls, number, """{"isSilent":true}""");

        using var enough = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendAsync(client, token, Address, Asks, QuestionAbout(number), cancellationToken: enough.Token));
    }

    /// <summary>
    /// Payzo has two tokens of its own, each for one question. Whoever steals the one learns nothing with it that the other one opens, and no person can
    /// give either of them.
    /// </summary>
    [Fact]
    public async Task The_token_for_names_opens_nothing_else_and_no_other_token_opens_names()
    {
        using var client = Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var names = await TokenForNamesAsync(client);

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Get, "userinfo", names));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, HttpMethod.Post, "phone-match", names));
        foreach (var (address, kind) in ((string, string)[])[("payments", Orders), ("payment-status", Questions), ("balance", "camt.060.001.05")])
        {
            Assert.Equal((address, HttpStatusCode.Forbidden), (address, (await SendAsync(client, names, address, kind, "anything")).Http));
        }

        foreach (var other in (string[])[payer.Token, (await OwnTokenAsync(client)).Token!])
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, other, Address, Asks, QuestionAbout(payer.Account))).Http);
        }

        using var stranger = Bank.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(stranger, names, Address, Asks, QuestionAbout(payer.Account))).Http);
    }

    [Theory]
    [InlineData("<Othr><Id>111</Id></Othr></Id></Acct>", "<Othr><Id></Id></Othr></Id></Acct>")] // no number
    [InlineData("<Acct><Id><Othr><Id>111</Id></Othr></Id></Acct>", "")]
    [InlineData("<PtyAndAcctId><Acct>", "<PtyAndAcctId><Pty><Nm>سارة</Nm></Pty><Acct>")] // whether somebody has an account here is nobody's business
    [InlineData("</Id></Acct>", "</Id><Nm>سارة</Nm></Acct>")] // the same: "true" would say to ISO that this name is right
    [InlineData("</Id></Acct>", "</Id><Ccy>SYP</Ccy></Acct>")] // nobody would look at that, so nobody may believe that it counts
    [InlineData("<Othr><Id>111</Id></Othr></Id></Acct>", "<Othr><Id>111</Id><Issr>somebody</Issr></Othr></Id></Acct>")]
    [InlineData("<Acct><Id><Othr><Id>111</Id></Othr></Id></Acct>", "<Acct><Id><IBAN>SY4711100000000000000111</IBAN></Id></Acct>")] // Syria has none
    [InlineData("</Acct><Agt><FinInstnId><Othr><Id>jasmine</Id></Othr></FinInstnId></Agt>", "</Acct>")] // no bank
    [InlineData("</Acct><Agt><FinInstnId><Othr><Id>jasmine</Id>", "</Acct><Agt><FinInstnId><Othr><Id>elsewhere</Id>")] // one that isn't here
    [InlineData("</Vrfctn>", "</Vrfctn><Vrfctn><Id>2</Id><PtyAndAcctId><Acct><Id><Othr><Id>222</Id></Othr></Id></Acct></PtyAndAcctId></Vrfctn>")] // two at once
    [InlineData("IdVrfctnReq", "IdVrfctnRpt")]
    [InlineData("<Document", "<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///etc/passwd\">]><Document")]
    public async Task A_question_that_is_not_about_one_account_here_is_refused(string part, string instead)
    {
        using var client = Bank.NewClient(Ours);
        var question = QuestionAbout("111");
        Assert.Contains(part, question, StringComparison.Ordinal);
        var token = await TokenForNamesAsync(client);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, token, Address, Asks, question)).Http);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, token, Address, Asks, question.Replace(part, instead, StringComparison.Ordinal))).Http);
    }

    /// <summary>
    /// The bank's own system has a problem, or a name that is none. The payer must not read "no such account" because of that, and never a part of a name: it
    /// could be somebody else's.
    /// </summary>
    [Theory]
    [MemberData(nameof(NoNames))]
    public async Task A_mistake_in_the_core_system_is_no_answer(string? name)
    {
        await using var bank = BankWithCore(
            clock: null, right => new HasATroubledRegister(right, () => name is null ? throw new InvalidOperationException("The power is out.") : new(NameOutcome.Told, name)));
        using var client = bank.NewClient(Ours);

        Assert.Equal(HttpStatusCode.InternalServerError, (await SendAsync(client, await TokenForNamesAsync(client), Address, Asks, QuestionAbout("111"))).Http);
    }

    /// <summary>Not even an answer, then nothing that anybody could read, and then too much for ISO.</summary>
    public static TheoryData<string?> NoNames => new([null, "", "     ", "\n", "\u200F", "4417", new string('\u0633', 141)]);

    /// <summary>
    /// Whoever builds the other side reads the examples in ADR 0004. So its question gets its answer, but for the number and the time that each answer has of its
    /// own.
    /// </summary>
    [Fact]
    public async Task The_examples_in_the_decision_record_are_right()
    {
        var examples = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "0004-bank-connection.md")).Split("```xml").Skip(1).Select(rest => XElement.Parse(rest.Split("```")[0])).ToList();
        Assert.Equal([Asks, Answers], examples.Select(one => one.Name.NamespaceName.Split(':')[^1]));
        var (question, answer) = (examples[0], examples[1]);
        XNamespace iso = answer.Name.Namespace;
        await using var bank = BankWithCore(clock: null, right => new HasATroubledRegister(right, () => new(NameOutcome.Told, answer.Descendants(iso + "Nm").Single().Value)));
        using var client = bank.NewClient(Ours);

        var said = await SendAsync(client, await TokenForNamesAsync(client), Address, Asks, question.ToString()); // with its line breaks, as people see it

        Assert.Equal(HttpStatusCode.OK, said.Http);
        var read = XElement.Parse(said.Text!);
        foreach (var own in (string[])["MsgId", "CreDtTm"])
        {
            read.Descendants(iso + "Assgnmt").Single().Element(iso + own)!.Value = answer.Descendants(iso + "Assgnmt").Single().Element(iso + own)!.Value;
        }

        Assert.Equal(answer.ToString(), read.ToString());
    }

    /// <summary>Old systems have columns of a fixed width, and fill them up.</summary>
    [Fact]
    public async Task A_name_is_told_without_the_spaces_around_it()
    {
        await using var bank = BankWithCore(clock: null, right => new HasATroubledRegister(right, () => new(NameOutcome.Told, "  سارة النجار          ")));
        using var client = bank.NewClient(Ours);

        Assert.Equal("سارة النجار", (await AskForNameAsync(client, "111")).Name);
    }

    /// <summary>The bank's customer has never agreed that anything about them stays anywhere. So the gateway keeps it as short and as well as an answer about a balance.</summary>
    [Fact]
    public async Task Neither_the_number_nor_the_name_stays_readable_in_the_gateway()
    {
        var log = new LogLines();
        await using var bank = Bank.Another(services: services => services.AddSingleton<ILoggerProvider>(log), settings: [Bank.ItsName, ("Logging:LogLevel:Default", "Information")]);
        using var client = bank.NewClient(Ours);
        var (number, token) = (await OpenAsync(), await TokenForNamesAsync(client));
        var payload = PayloadOf(QuestionAbout(number));
        var signed = await SignAsync(Asks, payload);

        var first = await SendSignedAsync(client, token, Address, signed, $"{payload["jti"]}");
        var name = Read(first).Name;
        Assert.NotNull(name);
        Assert.Equal(first, await SendSignedAsync(client, token, Address, signed, $"{payload["jti"]}")); // it got lost on the way, so it is the same one again

        var kept = await Server.AskAsync($"select row_to_json(one)::text from gateway.given_answers one where question_id = '{payload["jti"]}'", "test_bank_gateway");
        Assert.Contains($"{payload["jti"]}", kept, StringComparison.Ordinal);
        Assert.Contains(log.All, line => line.Contains("whose account a number is", StringComparison.Ordinal));
        foreach (var secret in (string[])[number, name])
        {
            Assert.DoesNotContain(secret, kept, StringComparison.Ordinal);
            Assert.DoesNotContain(log.All, line => line.Contains(secret, StringComparison.Ordinal));
        }
    }

    private sealed class HasATroubledRegister(ICoreSystem right, Func<NameAnswer> says) : OtherCoreSystem(right)
    {
        public override async Task<NameAnswer> FindNameAsync(string partner, string accountNumber, CancellationToken cancellationToken)
        {
            await Task.Yield(); // as a real one, which says it only after a while
            Assert.Equal("payzo", partner); // a bank can count for each partner
            return says();
        }
    }

    private static async Task TellAsync(HttpClient controls, string number, string wish)
    {
        using var content = new StringContent(wish, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.NoContent, (await controls.PostAsync($"accounts/jasmine/{number}", content, Cancelled)).StatusCode);
    }

    /// <summary>What the bank said, as somebody reads it who knows ISO's message and nothing of our code.</summary>
    private sealed record Report(string? IsRight, string? Reason, string? Name, string? Question, string? Message, string? Account, string? Bank);

    private async Task<Report> AskForNameAsync(HttpClient client, string number, string bank = "jasmine")
    {
        var answer = await SendAsync(client, await TokenForNamesAsync(client), Address, Asks, QuestionAbout(number, bank));
        Assert.Equal(HttpStatusCode.OK, answer.Http);
        return Read(answer);
    }

    private static async Task<string> TokenForNamesAsync(HttpClient client)
    {
        var (error, token) = await OwnTokenAsync(client, "account-name");
        Assert.Null(error);
        return token!;
    }

    private static Report Read(BankAnswer answer)
    {
        var message = IsoMessages.Read(Answers, answer.Text!); // it fits ISO's schema
        XNamespace iso = $"urn:iso:std:iso:20022:tech:xsd:{Answers}";
        var report = Assert.Single(message.Elements(iso + "Rpt"));
        return new(
            Find(report, "Vrfctn"), Find(report, "Rsn", "Cd"), Find(report, "UpdtdPtyAndAcctId", "Pty", "Nm"), Find(report, "OrgnlId"), Find(message, "OrgnlAssgnmt", "MsgId"),
            Find(report, "OrgnlPtyAndAcctId", "Acct", "Id", "Othr", "Id"), Find(report, "OrgnlPtyAndAcctId", "Agt", "FinInstnId", "Othr", "Id"));

        string? Find(XElement start, params string[] path) => path.Aggregate((XElement?)start, (place, name) => place?.Element(iso + name))?.Value;
    }

    internal static string QuestionAbout(string number, string bank = "jasmine") =>
        $"""
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:{Asks}"><IdVrfctnReq><Assgnmt><MsgId>the-message</MsgId><CreDtTm>{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</CreDtTm><Assgnr><Pty/></Assgnr><Assgne><Agt><FinInstnId><Othr><Id>{bank}</Id></Othr></FinInstnId></Agt></Assgne></Assgnmt><Vrfctn><Id>the-question</Id><PtyAndAcctId><Acct><Id><Othr><Id>{number}</Id></Othr></Id></Acct><Agt><FinInstnId><Othr><Id>{bank}</Id></Othr></FinInstnId></Agt></PtyAndAcctId></Vrfctn></IdVrfctnReq></Document>
        """;
}
