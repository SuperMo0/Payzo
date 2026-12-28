using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// A bank says that something happened to a payment. That is only a hint: Payzo asks the bank, and what the bank answers to that is what counts
/// (ADR 0004, ADR 0005). So a message that is false, late, twice or lost changes no result. <see cref="BankDoorTests"/> has who may speak at all.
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
    [Theory]
    [InlineData("the money has arrived")]
    [InlineData("ACCC")]
    [InlineData("RJCT")]
    public async Task A_message_makes_Payzo_ask_and_only_the_answer_counts(string says)
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient, payment) = await SettledAsync(stage);
        Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Minute));
        var asked = stage.Messenger.AllQuestions.Length;
        Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length); // without a message it isn't time yet

        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(await MessageAsync()));
        Assert.Equal("settled", await stage.StateAsync(payment));
        Assert.Equal("settled", await stage.TurnAsync(payment));
        Assert.True(stage.Messenger.AllQuestions.Length > asked);

        await stage.TellBankAsync(payer, new());
        await stage.TellBankAsync(recipient, new());
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(await MessageAsync())).Status);
        Assert.Equal("settled", await stage.StateAsync(payment));
        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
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

    /// <summary>
    /// The bank's answer is on its way to Payzo, and says that everything went well. At this very moment money comes back, and the bank tells us. If
    /// the end of this turn wiped that away, nobody would ever ask again about a payment that has ended.
    /// </summary>
    [Fact]
    public async Task A_message_that_arrives_while_Payzo_is_asking_is_not_lost()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Questions = async (bring, _) =>
        {
            var answer = await bring();
            stage.Messenger.Questions = Messenger.Through;
            await stage.SendBackAsync(payment, 300);
            await SayThatItCameBackAsync(stage, payment, payer);
            return answer;
        };

        Assert.Equal("completed", await stage.TurnAsync(payment));
        Assert.Equal("", await stage.ReportsAsync(payment));

        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal("CameBackAfterTheEnd", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// Money of a payment comes back days after it was called "sent". The ending stays, and so do the books (#36 books it with its next part).
    /// People hear of each part once, however often the bank says it and however often Payzo asks.
    /// </summary>
    [Fact]
    public async Task What_comes_back_after_the_end_is_found_and_reported_once_for_each_line()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var ledger = await stage.LedgerAsync(payment);
        stage.Clock.Advance(TimeSpan.FromDays(3));

        await stage.SendBackAsync(payment, 300);
        for (var i = 0; i < 3; i++)
        {
            await SayThatItCameBackAsync(stage, payment, payer);
            Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
        }

        Assert.Equal(2, Reported()); // at each of the two banks it is a line of its own
        await stage.SendBackAsync(payment, 100);
        await SayThatItCameBackAsync(stage, payment, payer);
        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));

        Assert.Equal(4, Reported());
        Assert.Equal(ledger, await stage.LedgerAsync(payment));
        Assert.Equal("sending completed", await stage.StepsAsync(payment));
        await payer.Browser.UnlockAsync();
        Assert.Equal("completed", await payer.StateAsync(payment));

        int Reported() => stage.Log.All.Count(line => line == $"Payment {payment} needs people to look at it: CameBackAfterTheEnd.");
    }

    /// <summary>
    /// The bank says that money left although it had refused the payment, or that all of it is there although it had come back. That changes no
    /// ending, and people have to look at it.
    /// </summary>
    [Fact]
    public async Task What_contradicts_an_ending_changes_nothing_and_is_reported()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(Refuses: Refusal.NotEnoughMoney));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("refused", await stage.TurnAsync(payment));

        await stage.TellBankAsync(payer, new());
        await server.AskAsync(
            $"""
            insert into core.bookings (id, arrival_id, bank, to_bank, partner, reference, from_account, to_account, amount, is_from_gateway, booked_at)
            values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'cloud', 'payzo', '{payment:N}', '{payer.AccountNumber}', '{recipient.AccountNumber}', 750, true, '{stage.Clock.GetUtcNow():O}')
            """, "test_bank_core");
        await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))));

        Assert.Equal("refused", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal("Contradiction", await stage.ReportsAsync(payment));
        Assert.Equal("sending refused", await stage.StepsAsync(payment));
    }

    /// <summary>
    /// The payment ended as refused before anything was sent, and the approval is only seconds old. By now, everything that it needs is there. A bank
    /// that speaks about it makes Payzo ask. It must never make Payzo send.
    /// </summary>
    [Fact]
    public async Task A_payment_that_has_ended_is_asked_about_and_never_sent()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.True(await stage.RefuseUnsentAsync(payment));

        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))))).Status);

        Assert.Equal("refused", await stage.TurnAsync(payment, 2 * Second));
        Assert.NotEmpty(stage.Messenger.AllQuestions);
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// Later, what stands in this table is booked. So it holds only what a bank has answered to our own question. A bank that says "300 lira came back"
    /// by itself, however well it signs that, has written nothing into it, and neither can the server change what is there.
    /// </summary>
    [Fact]
    public async Task A_message_never_writes_a_line_and_only_an_answer_does()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        var payment = await payer.PayAsync(recipient, 75_000);
        await stage.TurnAsync(payment);
        var before = await LinesAsync();
        Assert.Equal("Payer -75000, Recipient 75000", before);

        var invented = await stage.ArrivedAsync(server, payment, recipient) with { Bank = "jasmine", Account = payer.AccountNumber, Amount = "300.00", Line = "invented", WhyBack = "AC04" };
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(invented)))).Status);
        Assert.Equal(before, await LinesAsync());
        await stage.TurnAsync(payment, 2 * Second);

        Assert.Equal(before, await LinesAsync());
        Assert.Equal("", await stage.ReportsAsync(payment));
        await using var connection = new NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var question = new NpgsqlCommand(
            "select concat_ws(' ', has_table_privilege('payments.lines', 'INSERT'), has_any_column_privilege('payments.lines', 'UPDATE'), has_table_privilege('payments.lines', 'DELETE'))", connection);
        Assert.Equal("t f f", await question.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<PostgresException>(() => stage.AskAsync($"delete from payments.lines where payment_id = '{payment}'")); // also for the owner

        Task<string> LinesAsync() => stage.AskAsync($"select string_agg(side || ' ' || amount, ', ' order by side, amount) from payments.lines where payment_id = '{payment}'");
    }

    /// <summary>
    /// A bank says something about payments that ended long ago, perhaps about thousands. Meanwhile somebody else is paying, and waits for the same
    /// bank. When there are few places left there, those that have ended wait.
    /// </summary>
    [Fact]
    public async Task Payments_without_an_ending_come_before_those_that_have_ended()
    {
        const string name = "payzo_ended_wait";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.StartCarrying(database, settings: [("Payments:AtOnceAtOneBank", "4"), ("Payments:KeptForNewPayments", "1")]);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var (ended, open) = (await payer.PayAsync(recipient, 100), await payer.PayAsync(recipient, 200));
        await payer.UntilAsync(ended, "completed");
        await payer.UntilAsync(open, "completed");
        var place = copy.Services.GetRequiredService<BankPlaces>().TryTake("jasmine", isNew: false)!; // somebody waits there, and there is room for two more

        await server.AskAsync($"update payments.payments set told_at = now(), next_at = approved_at where id = '{ended}'", name);
        await server.AskAsync($"update payments.payments set state = 'checking', next_at = approved_at where id = '{open}'", name);
        await UntilAsync($"select next_at > approved_at from payments.payments where id = '{open}'");
        Assert.Equal("True", await server.AskAsync($"select next_at = approved_at and told_at is not null from payments.payments where id = '{ended}'", name));

        place.Dispose();
        await UntilAsync($"select told_at is null from payments.payments where id = '{ended}'");

        async Task UntilAsync(string isSo)
        {
            for (var i = 0; await server.AskAsync(isSo, name) != "True"; i++)
            {
                Assert.True(i < 400, isSo);
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// A bank that tells us of every payment would make Payzo ask about each once more, for nothing. So a line that the ending was booked with
    /// asks nothing. Anything else does: the same money under another reference could be there a second time.
    /// </summary>
    [Theory]
    [InlineData("the same line", false)]
    [InlineData("another reference", true)]
    [InlineData("a status", true)]
    public async Task Only_what_says_nothing_new_about_a_payment_that_has_ended_asks_nothing(string what, bool asks)
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        // Its own bank says only that the money has left, so the other one is asked too, and Payzo sees the line there.
        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        var asked = stage.Messenger.AllQuestions.Length;
        var line = await stage.ArrivedAsync(server, payment, recipient);

        var message = what == "a status"
            ? stage.Sign(server, BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "ACCC"))
            : stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(what == "the same line" ? line : line with { Line = "another" }));
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(message)).Status);

        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(asks, stage.Messenger.AllQuestions.Length > asked);
        Assert.Equal($"fits {payment}", await stage.KeptOfAsync(message)); // it is the bank's word, also if nobody needed it
        Assert.Equal("", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// The bank says that something happened, and then answers nothing. Payzo doesn't forget that it has to ask. But it asks as often as about any
    /// other payment, less and less, and gives up after a week. Then people hear of it. A new message begins all of that anew.
    /// </summary>
    [Fact]
    public async Task While_the_bank_is_silent_Payzo_asks_about_an_ended_payment_less_and_less_and_for_a_week()
    {
        await using var stage = Stage.Build(server, controls: true, settings:
            [("Banks:Gateways:0:Times:AskAtFirstEvery", "00:00:10"), ("Banks:Gateways:0:Times:AskThenEvery", "00:30:00")]);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        stage.Clock.Advance(TimeSpan.FromDays(30));
        await stage.SendBackAsync(payment, 300);
        await SayThatItCameBackAsync(stage, payment, payer);
        stage.Messenger.Questions = Messenger.Lost;

        // Each time both banks are asked.
        Assert.InRange(await AskedForAsync(Minute), 10, 14); // every ten seconds
        Assert.InRange(await AskedForAsync(TimeSpan.FromHours(23)), 88, 94); // every half an hour
        await AskedForAsync(TimeSpan.FromHours(1));
        Assert.InRange(await AskedForAsync(TimeSpan.FromHours(10)), 18, 22); // every hour
        Assert.Equal(("completed", ""), (await stage.StateAsync(payment), await stage.ReportsAsync(payment)));

        await AskedForAsync(TimeSpan.FromDays(6));
        Assert.Equal("NoAnswerAfterTheEnd", await stage.ReportsAsync(payment));
        Assert.Equal(0, await AskedForAsync(TimeSpan.FromDays(3)));

        await SayThatItCameBackAsync(stage, payment, payer);
        Assert.InRange(await AskedForAsync(Minute), 10, 14);
        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal(2, await AskedForAsync(TimeSpan.FromDays(1))); // both have answered, so now it is over
        Assert.Equal(("completed", "NoAnswerAfterTheEnd CameBackAfterTheEnd"), (await stage.StateAsync(payment), await stage.ReportsAsync(payment)));

        async Task<int> AskedForAsync(TimeSpan time)
        {
            var (before, ends) = (stage.Messenger.AllQuestions.Length, stage.Clock.GetUtcNow() + time);
            while (await stage.ReadAsync(payment, "told_at") != "" && await stage.NextAsync(payment) is var next && next < ends)
            {
                await stage.TurnAsync(payment, next > stage.Clock.GetUtcNow() ? next - stage.Clock.GetUtcNow() : TimeSpan.Zero);
            }

            stage.Clock.Advance(ends - stage.Clock.GetUtcNow());
            return stage.Messenger.AllQuestions.Length - before;
        }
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
    [Theory]
    [InlineData("an unknown payment", "UnknownPayment")]
    [InlineData("another reference", "DoesNotFit")]
    [InlineData("another amount", "DoesNotFit")]
    [InlineData("too much back", "DoesNotFit")]
    [InlineData("another currency", "DoesNotFit")]
    [InlineData("another account", "DoesNotFit")]
    [InlineData("the payer's account at the recipient's bank", "DoesNotFit")]
    [InlineData("a bank of somebody else", "DoesNotFit")]
    [InlineData("two payments", "Unreadable")]
    [InlineData("a status with another amount", "DoesNotFit")]
    [InlineData("a status of an unknown payment", "UnknownPayment")]
    public async Task What_does_not_fit_makes_nobody_ask_and_is_kept_with_the_reason(string what, string report)
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient, payment) = await SettledAsync(stage);
        await stage.TurnAsync(payment, 2 * Minute);
        var (asked, right) = (stage.Messenger.AllQuestions.Length, await stage.ArrivedAsync(server, payment, recipient));

        var message = what.StartsWith("a status", StringComparison.Ordinal)
            ? stage.Sign(server, BankNews.Status, what == "a status with another amount"
                ? await stage.StatusOfAsync(payment, payer, recipient, "ACCC", amount: "751.00")
                : await stage.StatusOfAsync(payment, payer, recipient, "ACCC", uetr: $"{Guid.NewGuid()}"))
            : stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(what switch
            {
                "an unknown payment" => [right with { Uetr = $"{Guid.NewGuid()}" }],
                "another reference" => [right with { Reference = $"{Guid.NewGuid():N}" }],
                "another amount" => [right with { Amount = "751.00" }],
                "too much back" => [right with { Bank = "jasmine", Account = payer.AccountNumber, Amount = "750.01", WhyBack = "AC04" }],
                "another currency" => [right with { Currency = "USD" }],
                "another account" => [right with { Account = "100000000001" }],
                "the payer's account at the recipient's bank" => [right with { Account = payer.AccountNumber }],
                "a bank of somebody else" => [right with { Bank = "palm" }],
                _ => [right, right with { Uetr = $"{Guid.NewGuid()}" }],
            }));

        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(message));

        Assert.Equal(report == "DoesNotFit" ? $"{report} {payment}" : report, await stage.KeptOfAsync(message));
        Assert.Equal("settled", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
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

    private async Task SayThatItCameBackAsync(Stage stage, Guid payment, Person payer) => Assert.Equal(
        HttpStatusCode.NoContent,
        (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))))).Status);
}
