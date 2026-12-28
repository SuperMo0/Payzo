using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// A bank says that something happened to a payment. That is only a hint: Payzo asks the bank, and what the bank answers to that is what counts
/// (ADR 0004, ADR 0005). So a message that is false, late, twice or lost leads to no ending. All it can do is to keep Payzo from believing that a bank
/// never had the payment. <see cref="BankDoorTests"/> has who may speak at all, and <see cref="AfterTheEndTests"/> what happens after the end.
/// </summary>
public sealed class BankNewsTests(PayzoServer server)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly Wish NeverSaysThatMoneyArrived = new(SaysArrived: false);

    /// <summary>
    /// The money has left, and nobody has confirmed that it arrived. After the first minute Payzo asks once a minute. A message makes it ask at
    /// once, and as long as the banks' answers say nothing new, nothing changes, whatever the message says.
    /// </summary>
    [Fact]
    public async Task A_message_makes_Payzo_ask_and_only_the_answer_counts()
    {
        await using var stage = Stage.Build(server, controls: true);
        List<(string Says, (Person Payer, Person Recipient, Guid Payment) Settled)> all = [];
        foreach (var says in (string[])["the money has arrived", "ACCC", "RJCT"])
        {
            all.Add((says, await SettledAsync(stage)));
        }

        foreach (var (says, (payer, recipient, payment)) in all)
        {
            Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Minute));
            var asked = stage.Messenger.AllQuestions.Length;
            Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Second));
            Assert.Equal(asked, stage.Messenger.AllQuestions.Length); // without a message it isn't time yet

            Assert.Equal((says, new(HttpStatusCode.NoContent, "", null)), (says, await stage.Http.TellAsync(await MessageAsync())));
            Assert.Equal((says, "settled"), (says, await stage.StateAsync(payment)));
            Assert.Equal((says, "settled"), (says, await stage.TurnAsync(payment)));
            Assert.True(stage.Messenger.AllQuestions.Length > asked);

            await stage.TellBankAsync(payer, new());
            await stage.TellBankAsync(recipient, new());
            Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(await MessageAsync())).Status);
            Assert.Equal((says, "settled"), (says, await stage.StateAsync(payment)));
            Assert.Equal((says, "completed"), (says, await stage.TurnAsync(payment, 2 * Second)));
            Assert.Equal(
                [
                    "sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "settled: bank/jasmine/pending +75000, bank/jasmine/final -75000",
                    "completed: bank/cloud/pending -75000, bank/cloud/final +75000",
                ],
                await stage.LedgerAsync(payment));
            Assert.Equal("", await stage.ReportsAsync(payment));

            async Task<string> MessageAsync() => says == "the money has arrived"
                ? stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient)))
                : stage.Sign(server, BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, says));
        }
    }

    /// <summary>A bank that isn't sure whether we got a message sends it again, with the same number and a new signature.</summary>
    [Fact]
    public async Task The_same_message_twice_is_one_question_and_is_kept_once()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (_, recipient, payment) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var text = BankNews.Write(await stage.ArrivedAsync(server, payment, recipient));
        var first = stage.Sign(server, BankNews.MoneyMoved, text);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(first)).Status);
        await stage.TurnAsync(payment, 2 * Second);
        var asked = stage.Messenger.AllQuestions.Length;

        stage.Clock.Advance(3 * Second);
        var again = stage.Sign(server, BankNews.MoneyMoved, text, BankNews.NumberOf(first));
        Assert.NotEqual(first, again);
        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(again));

        await stage.TurnAsync(payment, 2 * Second);
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
        Assert.Equal($"fits {payment}", await stage.KeptOfAsync(first));
    }

    /// <summary>A number belongs to one message for good. Another one under it counts for nothing, and people hear of it.</summary>
    [Fact]
    public async Task The_same_number_with_other_content_is_refused_and_asks_nothing()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (_, recipient, payment) = await SettledAsync(stage);
        var (_, _, other) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var first = stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, other, recipient)));
        await stage.Http.TellAsync(first);
        var asked = stage.Messenger.AllQuestions.Length;

        var second = stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient)), BankNews.NumberOf(first));
        var said = await stage.Http.TellAsync(second);

        Assert.Equal((HttpStatusCode.BadRequest, "number-used"), (said.Status, said.Problem));
        await stage.TurnAsync(payment, 2 * Second);
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
        Assert.Contains(stage.Log.All, line => line.Contains("has the number of another message", StringComparison.Ordinal));
    }

    /// <summary>A bank that floods us about one payment gets one question every two seconds for it, and no more.</summary>
    [Fact]
    public async Task Many_messages_about_one_payment_are_one_question()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (_, recipient, payment) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var before = stage.Messenger.AllQuestions.Length;

        for (var round = 1; round <= 3; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 10).Select(async i =>
            {
                var line = await stage.ArrivedAsync(server, payment, recipient) with { Line = $"{round}-{i}" };
                Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(line)))).Status);
            }));
            // Payzo has asked at this very moment, so the next question has to wait.
            await stage.TurnAsync(payment);
            await stage.TurnAsync(payment, Second);
            Assert.Equal(before + (2 * (round - 1)), stage.Messenger.AllQuestions.Length);
            await stage.TurnAsync(payment, Second);
            Assert.Equal(before + (2 * round), stage.Messenger.AllQuestions.Length); // each asks two banks
        }
    }

    /// <summary>
    /// What isn't about one of our payments, or not about this one, makes nobody ask. The bank hears the same as always: neither an error, because
    /// sending it again wouldn't help, nor a word that says whether there is such a payment. People find it beside the message.
    /// </summary>
    [Fact]
    public async Task What_does_not_fit_makes_nobody_ask_and_is_kept_with_the_reason()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient, payment) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var (asked, right) = (stage.Messenger.AllQuestions.Length, await stage.ArrivedAsync(server, payment, recipient));
        var doesNotFit = $"DoesNotFit {payment}";
        (string What, string Text, string Report)[] cases =
        [
            ("an unknown payment", BankNews.Write(right with { Uetr = $"{Guid.NewGuid()}" }), "UnknownPayment"),
            ("another reference", BankNews.Write(right with { Reference = $"{Guid.NewGuid():N}" }), doesNotFit),
            ("another amount", BankNews.Write(right with { Amount = "751.00" }), doesNotFit),
            ("too much back", BankNews.Write(right with { Bank = "jasmine", Account = payer.AccountNumber, Amount = "750.01", WhyBack = "AC04" }), doesNotFit),
            ("another currency", BankNews.Write(right with { Currency = "USD" }), doesNotFit),
            ("another account", BankNews.Write(right with { Account = "100000000001" }), doesNotFit),
            ("the payer's account at the recipient's bank", BankNews.Write(right with { Account = payer.AccountNumber }), doesNotFit),
            ("a bank of somebody else", BankNews.Write(right with { Bank = "palm" }), doesNotFit),
            ("two payments", BankNews.Write(right, right with { Uetr = $"{Guid.NewGuid()}" }), "Unreadable"),
            ("a status with another amount", await stage.StatusOfAsync(payment, payer, recipient, "ACCC", amount: "751.00"), doesNotFit),
            ("a status of an unknown payment", await stage.StatusOfAsync(payment, payer, recipient, "ACCC", uetr: $"{Guid.NewGuid()}"), "UnknownPayment"),
        ];

        var kept = new List<(string, string)>();
        foreach (var (what, text, _) in cases)
        {
            var message = stage.Sign(server, what.StartsWith("a status", StringComparison.Ordinal) ? BankNews.Status : BankNews.MoneyMoved, text);
            Assert.Equal((what, new(HttpStatusCode.NoContent, "", null)), (what, await stage.Http.TellAsync(message)));
            kept.Add((what, await stage.KeptOfAsync(message)));
        }

        Assert.Equal(cases.Select(one => (one.What, one.Report)), kept);
        Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
        Assert.Equal("", await stage.ReadAsync(payment, "first_told_at")); // no bank has named this payment, as far as anybody can tell
        Assert.DoesNotContain(stage.Log.All, line => line.Contains(recipient.AccountNumber, StringComparison.Ordinal) || line.Contains(right.Uetr, StringComparison.Ordinal));
    }

    /// <summary>
    /// Two banks, each with a connection and a key of its own. The second one signs a message about a payment of the first one. Its signature is
    /// right, and it isn't its payment. At the door of the first one, its key counts for nothing.
    /// </summary>
    [Fact]
    public async Task A_bank_cannot_speak_about_the_payment_of_another_bank()
    {
        var itsCertificate = KeysTests.NewEllipticCertificate();
        using var itsKey = X509Certificate2.CreateFromPem(itsCertificate, itsCertificate).GetECDsaPrivateKey()!;
        await using var other = server.Bank.Another(settings: ("Gateway:Keys:Signing:0", itsCertificate));
        await using var stage = Stage.Build(server, apart: true, controls: true, settings:
            [("Banks:Gateways:1:ServerAddress", other.Address.AbsoluteUri), ("Banks:Gateways:1:Issuer", other.Address.AbsoluteUri)]);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        await stage.TellBankAsync(recipient, NeverSaysThatMoneyArrived);
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("settled", await stage.TurnAsync(payment));
        await stage.TurnAsync(payment, 2 * Minute);
        var (asked, text) = (stage.Messenger.AllQuestions.Length, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient, "jasmine")));

        var atItsOwnDoor = BankNews.Sign(itsKey, other.Address.AbsoluteUri, stage.Clock.GetUtcNow(), BankNews.MoneyMoved, text);
        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(atItsOwnDoor, TestBankServer.AnotherConnection));
        Assert.Equal($"DoesNotFit {payment}", await stage.KeptOfAsync(atItsOwnDoor));

        var status = BankNews.Sign(
            itsKey, other.Address.AbsoluteUri, stage.Clock.GetUtcNow(), BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "RJCT", to: "jasmine"));
        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(status, TestBankServer.AnotherConnection));
        Assert.Equal($"DoesNotFit {payment}", await stage.KeptOfAsync(status));

        var atTheOthersDoor = BankNews.Sign(itsKey, server.Bank.Address.AbsoluteUri, stage.Clock.GetUtcNow(), BankNews.MoneyMoved, text);
        Assert.Equal(HttpStatusCode.BadRequest, (await stage.Http.TellAsync(atTheOthersDoor)).Status);
        Assert.Equal("nothing", await stage.KeptOfAsync(atTheOthersDoor));

        Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
    }

    /// <summary>
    /// Payzo stops between the two, or its database has no room: the payment is woken, and the message isn't kept. The bank hears that, and sends it
    /// again. If it heard "thank you", its word would be gone.
    /// </summary>
    [Fact]
    public async Task A_message_that_cannot_be_kept_comes_again_and_the_payment_is_asked_about_all_the_same()
    {
        await using var stage = Stage.Build(server, controls: true, database: await server.NewDatabaseAsync("payzo_news_not_kept"));
        var (_, recipient, payment) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var (asked, message) = (stage.Messenger.AllQuestions.Length, stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))));
        await BreakAsync(stage, BankNews.MoneyMoved);

        var said = await stage.Http.TellAsync(message);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "try-again"), (said.Status, said.Problem));
        Assert.NotNull(said.ComesAgainAfter);
        Assert.Equal("nothing", await stage.KeptOfAsync(message));
        await stage.TurnAsync(payment, 2 * Second);
        Assert.True(stage.Messenger.AllQuestions.Length > asked);

        await MendAsync(stage);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(message)).Status);
        Assert.Equal($"fits {payment}", await stage.KeptOfAsync(message));
    }

    /// <summary>
    /// The recipient's bank says that the money has arrived, and then answers nothing. Payzo doesn't forget that. But the payer's bank, which answers
    /// everything, must not pay for it: it is asked a few times more in the first minute, and then as often as if nobody had spoken.
    /// </summary>
    [Fact]
    public async Task A_bank_that_speaks_and_then_is_silent_costs_the_other_one_only_a_few_questions()
    {
        await using var stage = Stage.Build(server, controls: true, settings:
            [("Banks:Gateways:0:Times:AskAtFirstEvery", "00:00:10"), ("Banks:Gateways:0:Times:AskThenEvery", "00:30:00"), ("Banks:Gateways:0:Times:AskAfterADayEvery", "06:00:00")]);
        var (_, recipient, payment) = await SettledAsync(stage);
        Assert.Equal("settled", await stage.TurnAsync(payment, TimeSpan.FromDays(2))); // by now, Payzo asks once a day
        stage.Messenger.UnreachableBank = "cloud";
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(
            stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))))).Status);

        Assert.Equal(7, await stage.AskedForAsync(payment, Minute + (10 * Second), "jasmine")); // here every ten seconds
        Assert.Equal(6, await stage.AskedForAsync(payment, TimeSpan.FromDays(6), "jasmine"));
        Assert.NotEqual("", await stage.ReadAsync(payment, "told_at"));
        Assert.Equal(3, await stage.AskedForAsync(payment, TimeSpan.FromDays(3), "jasmine")); // it goes on after the week, as always
        Assert.Equal(("settled", ""), (await stage.StateAsync(payment), await stage.ReadAsync(payment, "told_at")));
    }

    /// <summary>
    /// The bank has the order, and none of its answers reaches Payzo. Then it loses its books, and says that it never had the payment. Payzo believes
    /// that, and the person reads that no money left. But if one of the two banks has named this payment in a message, somebody did have it. Then nobody says
    /// "not sent", or the person would pay again, and people look at it. That is all: Payzo sends the payment and asks about it as before.
    /// </summary>
    [Fact]
    public async Task Once_a_bank_has_named_a_payment_nobody_believes_that_it_never_had_it()
    {
        await using var stage = Stage.Build(server);
        var recipient = await stage.NewPersonAsync("cloud");
        Dictionary<string, Person> payers = [];
        foreach (var speaks in (string[])["nobody", "jasmine", "cloud"])
        {
            payers[speaks] = await stage.NewPersonAsync(); // all of them now: nobody links an account once the clock has moved
        }

        var seen = new List<(string, string)>();
        foreach (var (speaks, payer) in payers)
        {
            await payer.Browser.UnlockAsync();
            var payment = await payer.PayAsync(recipient, 75_000);
            (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);
            Assert.Equal("sending", await stage.TurnAsync(payment));
            await TellAsync(stage, payment, payer, recipient, speaks);
            var (orders, questions) = (stage.Messenger.AllOrders.Length, stage.Messenger.AllQuestions.Length);
            Assert.Equal("sending", await stage.TurnAsync(payment, 2 * Second));
            Assert.Equal((orders + 1, questions + 1), (stage.Messenger.AllOrders.Length, stage.Messenger.AllQuestions.Length));

            await ForgetAsync(server, stage, payment);
            await stage.AskedForAsync(payment, 20 * Minute);
            seen.Add((speaks, $"{await stage.StateAsync(payment)} {await stage.ReportsAsync(payment)}"));
            Assert.True(stage.Log.All.Count(line => line.StartsWith($"Payment {payment} needs people", StringComparison.Ordinal)) <= 2); // each reason once
        }

        Assert.Equal([("nobody", "refused "), ("jasmine", "checking Contradiction NoAnswer"), ("cloud", "checking Contradiction NoAnswer")], seen);
    }

    /// <summary>"I don't know it" is on its way to Payzo, and at this very moment the other bank says that the money is there.</summary>
    [Fact]
    public async Task A_bank_that_names_a_payment_at_the_last_moment_is_heard_too()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);
        Assert.Equal("sending", await stage.TurnAsync(payment));
        await ForgetAsync(server, stage, payment);
        await stage.AskedForAsync(payment, 15 * Minute);
        stage.Messenger.Questions = async (bring, _) =>
        {
            var answer = await bring();
            stage.Messenger.Questions = Messenger.Through;
            await TellAsync(stage, payment, payer, recipient, "cloud");
            return answer;
        };

        Assert.Equal("checking", await stage.TurnAsync(payment));
        Assert.Equal("checking", await stage.TurnAsync(payment, Minute));
        Assert.Equal("Contradiction NoAnswer", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// This is what people get out of it. The server's own loop takes care of the payment, and would ask again only in a minute. The bank says that
    /// something happened, and a moment later the payer reads how it ended.
    /// </summary>
    [Fact]
    public async Task With_a_message_a_payment_at_a_slow_bank_ends_within_seconds_and_not_at_the_next_question()
    {
        const string name = "payzo_with_news";
        var database = await server.NewDatabaseAsync(name);
        using var bankKey = Stage.BankKeyOf(server);
        var messenger = new Messenger { BankKey = bankKey, Questions = Messenger.Lost };
        await using var payzo = server.StartCarrying(
            database, services: services => Stage.Listen(services, messenger),
            settings: [("Banks:Gateways:0:Times:ClearAnswerWithin", "00:00:01"), ("Banks:Gateways:0:Times:AskAtFirstEvery", "00:01:00")]);
        var (payer, recipient) = (await server.NewPersonAsync(copy: payzo.Http), await server.NewPersonAsync("cloud", payzo.Http));
        var payment = await payer.PayAsync(recipient, 75_000);
        await payer.UntilAsync(payment, "checking");
        var next = await server.AskAsync($"select extract(epoch from next_at - now())::int from payments.payments where id = '{payment}'", name);
        Assert.InRange(int.Parse(next, CultureInfo.InvariantCulture), 30, 60);
        messenger.Questions = Messenger.Through;

        var line = new Moved(
            $"{payment:N}", await server.AskAsync($"select uetr from payments.payments where id = '{payment}'", name), "cloud", recipient.AccountNumber, "750.00", "CRDT", "line-1");
        Assert.Equal(HttpStatusCode.NoContent, (await payzo.Http.TellAsync(
            BankNews.Sign(bankKey, server.Bank.Address.AbsoluteUri, DateTimeOffset.UtcNow, BankNews.MoneyMoved, BankNews.Write(line)))).Status);

        await payer.UntilAsync(payment, "completed"); // it waits for 20 seconds at most
    }

    /// <summary>One of the two banks says something true about the payment: how it stands, or that the money has arrived.</summary>
    private async Task TellAsync(Stage stage, Guid payment, Person payer, Person recipient, string bank)
    {
        var message = bank switch
        {
            "jasmine" => stage.Sign(server, BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "ACSC")),
            "cloud" => stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))),
            _ => null,
        };
        Assert.True(message is null || (await stage.Http.TellAsync(message)).Status == HttpStatusCode.NoContent);
    }

    /// <summary>A payment whose money has left, and of which neither bank says that it arrived.</summary>
    private static async Task<(Person Payer, Person Recipient, Guid Payment)> SettledAsync(Stage stage)
    {
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        await stage.TellBankAsync(recipient, NeverSaysThatMoneyArrived);
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("settled", await stage.TurnAsync(payment));
        return (payer, recipient, payment);
    }
}
