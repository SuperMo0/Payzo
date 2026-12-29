using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.Extensions.Configuration;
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
public sealed class PaymentGatewayTests(PayzoServer server) : PaymentsByHand(server)
{
    [Fact]
    public async Task An_order_moves_the_money_and_the_answer_says_what_was_booked()
    {
        using var client = Server.Bank.NewClient(Ours);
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
        using var client = Server.Bank.NewClient(Ours);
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

    /// <summary>
    /// Rule 7, and what the status says then. The line that brings the money back has a reference of its own, the same each time, and ours, and
    /// says why. The bank says "it is there" for good once it was, and never if it wasn't.
    /// </summary>
    [Theory]
    [InlineData(true, "ACCC", "ACCC")]
    [InlineData(false, "ACSC", "RJCT")]
    public async Task What_comes_back_has_a_line_that_can_be_recognised(bool hadArrived, string before, string after)
    {
        using var client = Server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync("cloud"), "1250.50", ToBank: "cloud");
        if (!hadArrived)
        {
            await SendBackAsync("now() + interval '1 hour'"); // the other bank can't add it, and nobody knows that yet
        }

        Assert.Equal((before, null), Said(await OrderAsync(client, payer.Token, payment)));
        var left = ReferenceIn((await AskAsync(client, payment)).Lines!);
        await (hadArrived ? SendBackAsync("now()") : Server.AskAsync($"update core.returns set booked_at = now() where reference = '{payment.Reference}'", "test_bank_core"));

        var (here, again, there) = (await AskAsync(client, payment), await AskAsync(client, payment), await AskAsync(client, payment, bank: "cloud"));
        Assert.Equal((after, null), Said(here));
        Assert.Equal(LinesIn(here.Lines!), LinesIn(again.Lines!));
        Assert.Equal((left, "DBIT", "1250.50", null), LinesIn(here.Lines!)[0]);
        var back = LinesIn(here.Lines!)[1];
        Assert.Equal(("CRDT", "1250.50", "AC04"), (back.Direction, back.Amount, back.WhyBack));
        Assert.Equal(hadArrived ? ["CRDT", "DBIT"] : [], LinesIn(there.Lines!).Select(line => line.Direction));
        Assert.Equal(LinesIn(here.Lines!).Count + LinesIn(there.Lines!).Count, LinesIn(here.Lines!).Concat(LinesIn(there.Lines!)).Select(line => line.Reference).Distinct().Count());
        Assert.Equal(2, here.Lines!.Split($"<EndToEndId>{payment.Reference}</EndToEndId><UETR>{payment.Uetr}</UETR>").Length - 1);

        Task<string> SendBackAsync(string at) => Server.AskAsync(
            $"insert into core.returns values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', '{payment.Reference}', 1250.50, 'AC04', {hadArrived}, {at})", "test_bank_core");
    }

    private static List<(string? Reference, string? Direction, string? Amount, string? WhyBack)> LinesIn(string lines) =>
    [
        .. from line in lines.Split("<Ntry>").Skip(1)
           select (ReferenceIn(line), Between(line, "<CdtDbtInd>", "<"), Between(line, "<Amt Ccy=\"SYP\">", "<"), Between(line, "<RtrInf><Rsn><Cd>", "<")),
    ];

    /// <summary>Rule 6. The person was told that no money left, and may have paid in another way by now.</summary>
    [Fact]
    public async Task What_was_refused_stays_refused_also_when_there_is_enough_money_later()
    {
        using var client = Server.Bank.NewClient(Ours);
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
        await using var repaired = Server.Bank.Another(clock, settings: Server.Bank.ItsName);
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

    /// <summary>
    /// Rule 6. A core system has to remember a booking for 90 days, and may forget it after that. The gateway saw it in the books,
    /// so it goes on saying that the money has moved. And it never gives the same order to a core system that would carry it out
    /// again.
    /// </summary>
    [Theory]
    [InlineData("the core system said so")]
    [InlineData("somebody has seen it in the books")]
    public async Task What_was_booked_once_is_never_refused_later(string how)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var hasForgotten = false;
        await using var bank = BankWithCore(clock, right => new Forgetful(right, () => hasForgotten, stopsAfterBooking: how != "the core system said so"));
        using var client = bank.NewClient(Ours);
        var payer = await LinkAtServerAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        var ordered = await OrderAsync(client, payer.Token, payment, clock);
        Assert.Equal(how == "the core system said so" ? HttpStatusCode.OK : HttpStatusCode.InternalServerError, ordered.Http);
        if (how != "the core system said so")
        {
            Assert.Equal("ACCC", (await AskAsync(client, payment, clock: clock)).Status);
        }

        hasForgotten = true;
        clock.Advance(TimeSpan.FromDays(91));

        Assert.Equal(("ACCC", null), Said(await AskAsync(client, payment, clock: clock)));
        Assert.Equal(("ACCC", null), Said(await OrderAsync(client, (await RenewAsync(client, payer)).Token, payment, clock)));
        Assert.Equal(249_900m, await BalanceAsync(payer.Account));
    }

    /// <summary>
    /// Rule 6, for money that all came back without ever having arrived. The bank has called that refused, and it stays so. "It has left" would
    /// be wrong now, and so would "it is there".
    /// </summary>
    [Theory]
    [InlineData("the core system has forgotten the payment")]
    [InlineData("the core system says now that it had arrived")]
    [InlineData("the core system has forgotten that it came back")]
    public async Task What_came_back_and_was_called_refused_stays_so(string later)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        Func<Booking?, Booking?> says = booking => booking;
        await using var bank = BankWithCore(clock, right => new ChangesItsMind(right, booking => says(booking)));
        using var client = bank.NewClient(Ours);
        var payer = await LinkAtServerAsync();
        var payment = new Payment(payer.Account, await OpenAsync("cloud"), "100.00", ToBank: "cloud");
        await Server.AskAsync(
            $"insert into core.returns values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', '{payment.Reference}', 100, 'AC04', false, now() - interval '1 minute')", "test_bank_core");
        Assert.Equal(("RJCT", null), Said(await OrderAsync(client, payer.Token, payment, clock)));

        says = later switch
        {
            "the core system has forgotten the payment" => _ => null,
            "the core system says now that it had arrived" => booking => booking! with { HasArrived = true },
            _ => booking => booking! with { Returns = [] },
        };
        clock.Advance(TimeSpan.FromDays(91));

        Assert.Equal(("RJCT", null), Said(await AskAsync(client, payment, clock: clock)));
        Assert.Equal(("RJCT", null), Said(await OrderAsync(client, (await RenewAsync(client, payer)).Token, payment, clock)));
        Assert.Equal(("RJCT", null), Said(await AskAsync(client, payment, clock: clock)));
        Assert.Equal(250_000m, await BalanceAsync(payer.Account));
    }

    [Fact]
    public async Task After_the_link_has_ended_a_known_payment_gets_its_answer_and_a_new_one_none()
    {
        using var client = Server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);
        await Server.AskAsync($"delete from core.links where account_number = '{payer.Account}'", "test_bank_core");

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
        using var client = Server.Bank.NewClient(Ours);
        var (payer, thief) = (await LinkAsync(client), await LinkAsync(client));
        var payment = new Payment(payer.Account, thief.Account, "100.00");

        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(client, thief.Token, payment)).Http);
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(client, payer.Token, payment with { FromBank = "cloud" })).Http);
        Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(client, "nonsense", payment)).Http);
        foreach (var certificate in (X509Certificate2?[])[null, X509Certificate2.CreateFromPem(Stranger, Stranger)])
        {
            using var stolen = Server.Bank.NewClient(certificate);
            Assert.Equal(HttpStatusCode.Unauthorized, (await OrderAsync(stolen, payer.Token, payment)).Http);
        }

        var (_, onlyLooking) = await AskForTokenAsync(client, await GetCodeAsync(Server.Bank, client, ("scope", "openid offline_access account")));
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
        using var client = Server.Bank.NewClient(Ours);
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
        using var client = Server.Bank.NewClient(Ours);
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
    [InlineData("account-name account")]
    [InlineData("account-name payment-status")] // each question has a token of its own
    [InlineData(null)]
    public async Task Without_a_person_a_partner_gets_no_other_permission(string? scope)
    {
        using var client = Server.Bank.NewClient(Ours);

        Assert.Equal(("invalid_scope", null), await OwnTokenAsync(client, scope));
    }

    [Fact]
    public async Task The_partners_own_token_belongs_to_its_certificate()
    {
        using var client = Server.Bank.NewClient(Ours);
        var own = (await OwnTokenAsync(client)).Token!;
        var question = new Payment("1", "2", "1.00").Question("jasmine");

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, own, "payment-status", Questions, question)).Http);
        foreach (var certificate in (X509Certificate2?[])[null, X509Certificate2.CreateFromPem(Stranger, Stranger)])
        {
            using var stranger = Server.Bank.NewClient(certificate);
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
        using var client = Server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync("cloud"), "100.00", ToBank: "cloud");
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);
        Assert.True((await AskAsync(client, payment)).IsKnown);

        await Server.AskAsync($"update gateway.payment_orders set partner = 'another' where reference = '{payment.Reference}'", "test_bank_gateway");

        var never = await AskAsync(client, payment with { Reference = $"{Guid.NewGuid():N}" });
        Assert.Equal((HttpStatusCode.OK, """{"isKnown":false,"status":null,"lines":null}"""), (never.Http, never.Text));
        foreach (var bank in (string[])["jasmine", "cloud", "a-bank-that-is-not-here"])
        {
            Assert.Equal(never, await AskAsync(client, payment, bank));
        }
    }

    /// <summary>
    /// Another partner has found out our reference, and orders a payment of its own under it. It gets that one, and hears
    /// nothing of ours. Both references are the same, and the two banks behind them too.
    /// </summary>
    [Fact]
    public async Task Two_partners_can_use_the_same_reference_and_hear_nothing_of_each_other()
    {
        const string database = "test_bank_gateway_partners";
        var certificate = KeysTests.NewCertificate(subject: "CN=another");
        await Server.AskAsync($"create database {database} owner test_bank_gateway", "postgres");
        await using var bank = Server.Bank.Another(settings:
        [
            ("Gateway:Database", Server.BankDatabase("test_bank_gateway", database)),
            ("Gateway:Partners:1:Id", "another"),
            ("Gateway:Partners:1:Name:Ar", "تطبيق آخر"),
            ("Gateway:Partners:1:Name:En", "Another app"),
            ("Gateway:Partners:1:ReturnAddresses:0", ReturnTo),
            ("Gateway:Partners:1:KeysAddress", Server.Bank.Services.GetRequiredService<IConfiguration>()["Gateway:Partners:0:KeysAddress"]!),
            ("Gateway:Partners:1:Certificates:0", X509Certificate2.CreateFromPem(certificate).ExportCertificatePem()),
        ]);
        await bank.PrepareAsync();
        Bank = bank;
        using var client = bank.NewClient(Ours);
        using var theirClient = bank.NewClient(X509Certificate2.CreateFromPem(certificate, certificate));
        var (payer, theirPayer) = (await LinkAsync(client), await LinkAsync(theirClient, "another"));
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);

        Assert.False((await AskAsync(theirClient, payment, partner: "another")).IsKnown);
        // Theirs is too much for the account. Ours is in the books, and that must not become the answer.
        var theirs = payment with { From = theirPayer.Account, Amount = "250000.01" };
        foreach (var said in (BankAnswer[])[await OrderAsync(theirClient, theirPayer.Token, theirs, partner: "another"), await AskAsync(theirClient, theirs, partner: "another")])
        {
            Assert.Equal(("RJCT", "AM04"), Said(said));
            Assert.DoesNotContain("100.00", $"{said.StatusText}{said.Lines}", StringComparison.Ordinal);
            Assert.DoesNotContain(payer.Account, $"{said.StatusText}{said.Lines}", StringComparison.Ordinal);
        }

        // And with another one, the other way round: each has paid once, and each sees its own line.
        var (second, theirSecond) = (payment with { Reference = $"{Guid.NewGuid():N}" }, theirs with { Amount = "7.00" });
        theirSecond = theirSecond with { Reference = second.Reference };
        Assert.Equal("ACCC", (await OrderAsync(theirClient, theirPayer.Token, theirSecond, partner: "another")).Status);
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, second)).Status);
        var (ours, their) = (await AskAsync(client, second), await AskAsync(theirClient, theirSecond, partner: "another"));
        Assert.Contains("""<Amt Ccy="SYP">100.00</Amt>""", ours.Lines, StringComparison.Ordinal);
        Assert.Contains("""<Amt Ccy="SYP">7.00</Amt>""", their.Lines, StringComparison.Ordinal);
        Assert.NotEqual(ReferenceIn(ours.Lines!), ReferenceIn(their.Lines!));
        Assert.Equal((249_800m, 249_993m), (await BalanceAsync(payer.Account), await BalanceAsync(theirPayer.Account)));
    }

    /// <summary>
    /// The core system finds something under this reference that isn't this payment. That is a mistake in the bank, and nobody
    /// may hear "it is paid", or "it is refused", or see what it is.
    /// </summary>
    [Fact]
    public async Task What_is_booked_under_the_reference_and_is_not_this_payment_is_not_believed()
    {
        await using var bank = BankWithCore(clock: null, right => new MixesUp(right));
        using var client = bank.NewClient(Ours);
        var payer = await LinkAtServerAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");

        foreach (var said in (BankAnswer[])[await OrderAsync(client, payer.Token, payment), await AskAsync(client, payment)])
        {
            Assert.Equal(("RJCT", "DU04"), Said(said)); // it is about a name that was used twice, and no refusal
            Assert.DoesNotContain("<Ntry>", $"{said.StatusText}{said.Lines}", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Both_references_have_to_be_right_and_the_bank_has_to_be_one_of_the_two()
    {
        using var client = Server.Bank.NewClient(Ours);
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
        using var client = Server.Bank.NewClient(Ours);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, (await OwnTokenAsync(client)).Token!, "payment-status", Questions, question)).Http);
    }

    [Fact]
    public async Task What_the_gateway_remembers_of_a_payment_is_unreadable()
    {
        using var client = Server.Bank.NewClient(Ours);
        var payer = await LinkAsync(client);
        var payment = new Payment(payer.Account, await OpenAsync(), "176543.21");
        await OrderAsync(client, payer.Token, payment);
        await AskAsync(client, payment);

        var kept = await Server.AskAsync($"select row_to_json(one)::text from gateway.payment_orders one where reference = '{payment.Reference}'", "test_bank_gateway");

        Assert.Contains(payment.Reference, kept, StringComparison.Ordinal);
        foreach (var secret in (string[])[payment.From, payment.To, "176543"])
        {
            Assert.DoesNotContain(secret, kept, StringComparison.Ordinal);
        }
    }

    /// <summary>Has thrown its old bookings away one day, and knows none of their references any more.</summary>
    private sealed class Forgetful(ICoreSystem right, Func<bool> hasForgotten, bool stopsAfterBooking) : OtherCoreSystem(right)
    {
        public override async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
        {
            // To this one, the same order is a new one now.
            var answer = await base.BookAsync(hasForgotten() ? order with { Reference = $"{Guid.NewGuid():N}" } : order, cancellationToken);
            return stopsAfterBooking ? throw new InvalidOperationException("The power is out.") : answer;
        }

        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            hasForgotten() ? null : await base.FindBookingAsync(partner, reference, cancellationToken);
    }

    /// <summary>Says something else about a booking than it is.</summary>
    private sealed class ChangesItsMind(ICoreSystem right, Func<Booking?, Booking?> says) : OtherCoreSystem(right)
    {
        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            says(await base.FindBookingAsync(partner, reference, cancellationToken));
    }

    /// <summary>Gives the booking of somebody else.</summary>
    private sealed class MixesUp(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            await base.FindBookingAsync(partner, reference, cancellationToken) is { } booking ? booking with { Amount = 99 } : null;
    }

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
