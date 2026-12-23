using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using BankGateway.CoreSystem;
using BankMessages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Paying;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

using Way = Func<Func<Task<HttpResponseMessage>>, CancellationToken, Task<HttpResponseMessage>>;

/// <summary>
/// What happens to a payment after it was approved: how it gets to the bank, how Payzo finds out what became of it, and what
/// it says while it doesn't know. The money moves once or not at all, and nobody ever guesses.
/// </summary>
public sealed class CarryingTests(PayzoServer server)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The server saves a payment and is gone before it could call the bank. Another one starts later, and knows only what is
    /// in the database.
    /// </summary>
    [Fact]
    public async Task A_payment_that_was_saved_before_the_server_stopped_is_sent_by_the_next_one()
    {
        var database = await server.NewDatabaseAsync("payzo_stopped");
        Person payer, recipient;
        Guid payment;
        await using (var stopping = server.Start(settings: database)) // it never gets to sending
        {
            (payer, recipient) = (await server.NewPersonAsync("jasmine", stopping.Http), await server.NewPersonAsync("cloud", stopping.Http));
            payment = await payer.PayAsync(recipient, 50_000);
            Assert.Equal("sending", await payer.StateAsync(payment));
        }

        Assert.Equal(25_000_000, await server.MoneyAsync(payer));

        // Two copies start, as in production, and both want to take care of it.
        await using var next = server.StartCarrying(database);
        await using var another = server.StartCarrying(database);
        await (payer with { Browser = payer.Browser.Copy(next.Http) }).UntilAsync(payment, "completed");

        Assert.Equal((24_950_000, 25_050_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.Equal("sending completed", await server.StepsOfAsync(payment, "payzo_stopped"));
        Assert.Equal(2, (await server.LedgerOfAsync(payment, "payzo_stopped")).Length);
    }

    /// <summary>The bank has moved the money, and we never hear that it did. Sending again is right then, and must be free.</summary>
    [Fact]
    public async Task When_the_answer_is_lost_the_same_instruction_goes_out_again_and_the_money_moves_once()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("sending", await stage.TurnAsync(payment, i * 2 * Second));
        }

        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));

        Assert.Equal((24_950_000, 25_050_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        var orders = stage.Messenger.AllOrders;
        Assert.Equal(4, orders.Length);
        Assert.Single(orders.Select(order => (Between(order, "<EndToEndId>"), Between(order, "<UETR>"), Between(order, "<CdtTrfTxInf>"))).Distinct()); // the same payment each time
        Assert.Equal(4, orders.Select(order => Between(order, "<MsgId>")).Distinct().Count()); // in a new message
        Assert.Equal($"{payment:N}", Between(orders[0], "<EndToEndId>"));
        Assert.Equal('4', Between(orders[0], "<UETR>")[14]); // a UUID of version 4
    }

    [Fact]
    public async Task After_ten_seconds_without_an_answer_the_person_reads_that_we_are_checking()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Lost);

        var seen = await stage.WaitAsync(payment, 20 * Second);

        Assert.All(seen, turn => Assert.Equal((turn.At, turn.At < 10 * Second ? "sending" : "checking"), turn));
        Assert.Contains(seen, turn => turn.At == 10 * Second);
        Assert.Equal("checking", await payer.StateAsync(payment));
        // It is in the books, and not as final. The recipient hears nothing yet, because nothing has happened to them.
        Assert.Equal(["sending: bank/jasmine/pending -50000, bank/jasmine/pending +50000"], await stage.LedgerAsync(payment));
        Assert.Equal("unknown-payment", await recipient.StateAsync(payment));

        // And then the bank is back.
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Through, Messenger.Through);
        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal("sending checking completed", await stage.StepsAsync(payment));
        Assert.Equal("completed", await recipient.StateAsync(payment));
        Assert.Equal("", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// ADR 0005: sent for five minutes, asked every two seconds at first, then every minute, and every hour after a day. All of
    /// them are settings.
    /// </summary>
    [Fact]
    public async Task Payzo_sends_for_five_minutes_and_asks_less_and_less_often_until_there_is_an_ending()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        stage.Messenger.Orders = Messenger.Lost;

        var first = await stage.WaitAsync(payment, 5 * Minute - Second);
        Assert.Equal(first.Count, stage.Messenger.AllOrders.Length); // with every turn
        Assert.Equal([.. Enumerable.Range(0, 30).Select(i => i * 2 * Second), 1 * Minute, 2 * Minute, 3 * Minute, 4 * Minute], first.Select(turn => turn.At));

        var sent = stage.Messenger.AllOrders.Length;
        stage.Messenger.Questions = Messenger.Lost;
        var then = await stage.WaitAsync(payment, TimeSpan.FromHours(1));
        Assert.Equal(sent, stage.Messenger.AllOrders.Length); // never again
        Assert.Equal(56, then.Count);
        Assert.All(then, turn => Assert.Equal("checking", turn.State));

        // Much later there is still nobody who says how it ended. Now it is every hour, and people have been told.
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment));
        await payer.Browser.UnlockAsync();
        Assert.True((await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("isReported").GetBoolean());
        Assert.True((await payer.Browser.GetAsync("/payments")).Body.GetProperty("payments")[0].GetProperty("isReported").GetBoolean());
        await stage.TurnAsync(payment, TimeSpan.FromDays(2));
        var late = await stage.WaitAsync(payment, TimeSpan.FromDays(2) + TimeSpan.FromHours(4));
        Assert.Equal(3, late.Count(turn => turn.At > TimeSpan.FromDays(2) + TimeSpan.FromHours(1) + Minute));
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment)); // once
        Assert.Single(stage.Log.All, line => line == $"Payment {payment} needs people to look at it: NoAnswer.");
    }

    [Fact]
    public async Task The_times_of_a_bank_are_settings()
    {
        await using var stage = Stage.Build(server, settings:
            [("Banks:Gateways:0:Times:SendFor", "00:01:00"), ("Banks:Gateways:0:Times:ClearAnswerWithin", "00:00:03"), ("Banks:Gateways:0:Times:AskAtFirstEvery", "00:00:05"), ("Banks:Gateways:0:Times:UnknownCountsAfter", "00:07:00")]);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        stage.Messenger.Orders = Messenger.Lost;

        var seen = await stage.WaitAsync(payment, 10 * Minute);

        Assert.Equal((3 * Second, "checking"), seen[1]);
        Assert.Equal(8 * Second, seen[2].At);
        Assert.Equal("refused", seen[^1].State);
        Assert.InRange(seen[^1].At, 7 * Minute, 8 * Minute);
        Assert.Equal(seen.Count(turn => turn.At < Minute), stage.Messenger.AllOrders.Length);
    }

    /// <summary>
    /// "I don't know this payment" means that the bank never had it only once nothing can still be on its way. Before that, it
    /// only means "not yet".
    /// </summary>
    [Fact]
    public async Task A_payment_that_never_reached_the_bank_is_refused_after_fifteen_minutes_and_not_before()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        stage.Messenger.Orders = Messenger.Lost;

        var seen = await stage.WaitAsync(payment, 15 * Minute - Second);
        Assert.All(seen, turn => Assert.Contains(turn.State, (string[])["sending", "checking"]));

        Assert.Equal("refused", (await stage.WaitAsync(payment, 17 * Minute))[^1].State);
        await payer.Browser.UnlockAsync();
        var read = await payer.Browser.GetAsync($"/payments/{payment}");
        Assert.Equal(("refused", "bankNotReached"), (read.Body.GetProperty("state").GetString(), read.Body.GetProperty("reason").GetString()));
        Assert.Equal(
            ["sending: bank/jasmine/pending -50000, bank/jasmine/pending +50000", "refused: bank/jasmine/pending +50000, bank/jasmine/pending -50000"],
            await stage.LedgerAsync(payment));
        Assert.Equal(25_000_000, await server.MoneyAsync(payer));
        await recipient.Browser.UnlockAsync();
        Assert.Equal("unknown-payment", await recipient.StateAsync(payment)); // it was never any of their business
    }

    /// <summary>
    /// The bank has shown once that it has the payment, and later says that it doesn't know it. It has forgotten, or lost its
    /// books. Whether money moved, nobody can tell from that.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bank_that_had_a_payment_cannot_say_later_that_it_never_did(bool heardFromOrder)
    {
        await using var stage = Stage.Build(server, core: right => new Undecided(right));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = heardFromOrder
            ? ((Way)Messenger.Through, (Way)Messenger.Lost)
            : (Messenger.AnswerLost, Messenger.Through);
        await stage.TurnAsync(payment);
        Assert.NotEqual("", await stage.ReadAsync(payment, "heard_at"));

        // From now on the bank knows nothing.
        await server.AskAsync($"delete from gateway.payment_orders where reference = '{payment:N}'", "test_bank_gateway");
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Through);
        var seen = await stage.WaitAsync(payment, 30 * Minute);

        Assert.Equal("checking", seen[^1].State);
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment));
        Assert.Single(stage.Messenger.AllOrders); // once the bank has shown that it has it, Payzo only asks
    }

    /// <summary>
    /// Two copies of the server ask about the same payment. The bank tells the other one that it has it, and then loses its books.
    /// This copy read the payment before that, so what it remembers isn't enough to call it refused.
    /// </summary>
    [Fact]
    public async Task What_one_copy_has_heard_from_the_bank_counts_for_the_others_too()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        stage.Messenger.Orders = Messenger.Lost;
        await stage.TurnAsync(payment);
        stage.Messenger.Questions = async (bring, _) =>
        {
            await stage.NoteHeardAsync(payment); // by the other copy, while this one waits for its answer
            return await bring();
        };

        Assert.Equal("checking", await stage.TurnAsync(payment, 16 * Minute));

        Assert.Equal(["sending: bank/jasmine/pending -50000, bank/jasmine/pending +50000"], await stage.LedgerAsync(payment));
    }

    /// <summary>After ninety days a bank may have forgotten a payment. Then its "I don't know it" is worth nothing.</summary>
    [Fact]
    public async Task After_ninety_days_a_bank_that_knows_nothing_says_nothing()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Lost);
        await stage.TurnAsync(payment);
        await stage.TurnAsync(payment, 20 * Minute);
        stage.Messenger.Questions = Messenger.Through;

        Assert.Equal("checking", await stage.TurnAsync(payment, TimeSpan.FromDays(90)));
        Assert.NotEmpty(stage.Messenger.AllQuestions);
    }

    [Fact]
    public async Task A_bank_that_refuses_says_why_and_nothing_has_moved()
    {
        // More than there is in the account, and Payzo's own limit isn't in the way.
        await using var stage = Stage.Build(server, settings: ("Payments:MostSentADay", "30000000"));
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 25_000_001);

        Assert.Equal("refused", await stage.TurnAsync(payment));

        var read = await payer.Browser.GetAsync($"/payments/{payment}");
        Assert.Equal(("refused", "notEnoughMoney"), (read.Body.GetProperty("state").GetString(), read.Body.GetProperty("reason").GetString()));
        Assert.Equal(
            ["sending: bank/jasmine/pending -25000001, bank/cloud/pending +25000001", "refused: bank/jasmine/pending +25000001, bank/cloud/pending -25000001"],
            await stage.LedgerAsync(payment));
        Assert.Equal((25_000_000, 25_000_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.Equal("unknown-payment", await recipient.StateAsync(payment));

        // An ending is final, and nobody asks any more.
        var asked = stage.Messenger.AllQuestions.Length;
        await stage.TurnAsync(payment, TimeSpan.FromHours(1));
        Assert.Equal(asked, stage.Messenger.AllQuestions.Length);
    }

    /// <summary>
    /// The account is gone although a payment from it was on its way, for example because somebody has changed it in the database.
    /// Then Payzo can't send anything any more, but it can still ask. What is never sent never moves.
    /// </summary>
    [Fact]
    public async Task If_the_account_is_removed_before_anything_was_sent_the_payment_ends_as_refused()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        await stage.RemoveAccountAsync(payer);

        // Payzo knows by itself that nothing has gone out, and so that nothing ever will. Nobody has to wait for a bank.
        Assert.Equal("refused", await stage.TurnAsync(payment));

        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal("", await stage.ReadAsync(payment, "sent_at"));
        Assert.Equal("linkEnded", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Equal("sending refused", await stage.StepsAsync(payment));
        Assert.Equal(2, (await stage.LedgerAsync(payment)).Length);
        await stage.TurnAsync(payment, 20 * Minute);
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(25_000_000, await server.MoneyAsync(payer));
    }

    /// <summary>
    /// Two copies of the server have the same payment in their hands, because the first one was slow. One finds that it can't be
    /// sent any more, and the other one is about to send it. Whoever writes it down first is right, and the other one lets it be.
    /// </summary>
    [Fact]
    public async Task A_payment_is_never_both_sent_and_called_unsent()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (refused, sent) = (await payer.PayAsync(recipient, 100), await payer.PayAsync(recipient, 200));

        Assert.Equal((true, false), (await stage.RefuseUnsentAsync(refused), await stage.MayGoOutAsync(refused)));
        Assert.Equal((true, false), (await stage.MayGoOutAsync(sent), await stage.RefuseUnsentAsync(sent)));

        Assert.Equal(("refused", "sending"), (await stage.StateAsync(refused), await stage.StateAsync(sent)));
        Assert.True(await stage.MayGoOutAsync(sent)); // again, with the same references
    }

    /// <summary>
    /// The person has ended the permission at the bank. It says 403 to the order, and nobody signs that, so Payzo believes only
    /// the signed "I don't know it", when that counts. But then it can say why.
    /// </summary>
    [Fact]
    public async Task If_the_bank_gives_no_permission_any_more_the_person_reads_that_in_the_end()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        await server.AskAsync($"delete from core.links where account_number = '{payer.AccountNumber}'", "test_bank_core");

        var seen = await stage.WaitAsync(payment, 17 * Minute);

        Assert.NotEmpty(stage.Messenger.AllOrders);
        Assert.All(seen[..^1], turn => Assert.NotEqual("refused", turn.State));
        Assert.Equal("refused", seen[^1].State);
        Assert.InRange(seen[^1].At, 15 * Minute, 17 * Minute);
        await payer.Browser.UnlockAsync();
        Assert.Equal("linkEnded", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Equal(25_000_000, await server.MoneyAsync(payer));
    }

    /// <summary>The same, a moment later: the instruction was already out, and nobody has heard what became of it.</summary>
    [Theory]
    [InlineData("the account is removed")]
    [InlineData("the link is ended at the bank")]
    public async Task If_the_account_is_removed_after_something_was_sent_nobody_calls_the_payment_refused(string how)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);
        await stage.TurnAsync(payment);
        await (how == "the account is removed"
            ? stage.RemoveAccountAsync(payer)
            : server.AskAsync($"delete from core.links where account_number = '{payer.AccountNumber}'", "test_bank_core"));

        // The bank is silent for a while. By then, "I don't know it" would count.
        foreach (var later in (TimeSpan[])[10 * Second, 16 * Minute, Minute])
        {
            Assert.Equal("checking", await stage.TurnAsync(payment, later));
        }

        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Equal((24_950_000, 25_050_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
    }

    /// <summary>The person hangs up in the moment in which they approve. They have paid all the same, and see it later.</summary>
    [Fact]
    public async Task An_answer_that_never_reaches_the_app_can_be_asked_for_again()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (intent, key) = (await payer.IntentAsync(recipient, 50_000), Guid.NewGuid());
        var first = await payer.ApproveAsync(intent, key: key);
        var payment = first.Body.GetProperty("id").GetGuid();
        await stage.TurnAsync(payment);

        var again = await payer.ApproveAsync(intent, key: key);

        Assert.Equal((first.Status, first.Text), (again.Status, again.Text));
        Assert.Equal(payment, (await payer.Browser.GetAsync("/payments")).Body.GetProperty("payments")[0].GetProperty("id").GetGuid());
        Assert.Equal(24_950_000, await server.MoneyAsync(payer));
    }

    /// <summary>
    /// The two banks have nothing to do with each other here. The payer's bank can only know that the money has left, whatever
    /// it says. So the payment is settled, until the other bank says that it has the money.
    /// </summary>
    /// <param name="canSay">Whether the recipient's bank could say that the money is there.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_that_has_left_is_not_called_sent_before_the_other_bank_has_it(bool canSay)
    {
        await using var stage = Stage.Build(server, settings:
        [
            .. from setting in server.Bank.Settings
               where setting.Name.StartsWith("Banks:Gateways:0:", StringComparison.Ordinal) && !setting.Name.Contains(":Banks:1:", StringComparison.Ordinal)
               select (setting.Name.Replace("Gateways:0:", "Gateways:1:", StringComparison.Ordinal), setting.Value),
            ("Banks:Gateways:0:Banks:1:Id", "elsewhere"),
            ("Banks:Gateways:1:Id", "another-connection"),
            ("Banks:Gateways:1:Banks:0:Id", "cloud"),
            ("Banks:Gateways:1:Banks:0:Abilities:2", canSay ? "InstantAnswer" : "FindName"),
            ("Banks:Gateways:1:ServerAddress", "https://127.0.0.1:1/"), // it doesn't answer
            ("Banks:Gateways:0:Times:UsuallyArrivesWithin", "02:00:00"),
            ("Banks:Gateways:1:Times:UsuallyArrivesWithin", "03:00:00"),
        ]);
        var (payer, other) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("jasmine"));
        var recipient = await MoveToCloudAsync(stage, other);
        var payment = await payer.PayAsync(recipient, 75_000);

        Assert.Equal("settled", await stage.TurnAsync(payment));

        Assert.Equal(["settled", "settled"], [await payer.StateAsync(payment), await recipient.StateAsync(payment)]);
        Assert.Equal(
            ["sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "settled: bank/jasmine/pending +75000, bank/jasmine/final -75000"],
            await stage.LedgerAsync(payment));

        // Both read since when, and until when that is nothing unusual. Each reads the time of their own bank.
        foreach (var person in (Person[])[payer, recipient])
        {
            var read = (await person.Browser.GetAsync($"/payments/{payment}")).Body;
            Assert.InRange(read.GetProperty("leftAt").GetDateTimeOffset() - read.GetProperty("at").GetDateTimeOffset(), -5 * Second, 5 * Second);
            Assert.Equal(TimeSpan.FromHours(person == payer ? 2 : 3), read.GetProperty("usuallyBy").GetDateTimeOffset() - read.GetProperty("leftAt").GetDateTimeOffset());
            Assert.False(read.GetProperty("isOverdue").GetBoolean());
        }

        // Until the usual time there is no reason to tell people. Nor is it written down each time.
        var seen = await stage.WaitAsync(payment, TimeSpan.FromHours(1.9));
        Assert.All(seen, turn => Assert.Equal("settled", turn.State));
        Assert.Equal(("sending settled", ""), (await stage.StepsAsync(payment), await stage.ReportsAsync(payment)));

        // After it, they have to look, if the other bank could say that the money is there. It may stay so for good.
        seen = await stage.WaitAsync(payment, TimeSpan.FromHours(2.5));
        Assert.All(seen, turn => Assert.Equal("settled", turn.State));
        Assert.Equal(canSay ? "NotArrived" : "", await stage.ReportsAsync(payment));

        // Then nobody knows whether it arrived, and Payzo asks only once a day.
        await payer.Browser.UnlockAsync();
        Assert.True((await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("isOverdue").GetBoolean());
        var asked = stage.Messenger.AllQuestions.Length;
        seen = await stage.WaitAsync(payment, TimeSpan.FromDays(3));
        Assert.InRange(seen.Count, 2, 3);
        Assert.True(stage.Messenger.AllQuestions.Length > asked);
    }

    /// <summary>
    /// The money left, and later all of it is back. The test banks can't do that yet, so the test changes what they say, and signs
    /// it with their key. Both people read when it happened, by the bank's own books and not by when Payzo heard of it.
    /// </summary>
    [Fact]
    public async Task Money_that_came_back_is_returned_and_both_times_are_there()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = LeftAndNothingElse;
        Assert.Equal("settled", await stage.TurnAsync(payment));

        var cameBack = stage.Clock.GetUtcNow() + 20 * Minute;
        stage.Messenger.Changes = said =>
        {
            said = LeftAndNothingElse(said);
            var line = LineIn(said);
            return line is null ? said : said.Replace(line, line + line
                .Replace("<CdtDbtInd>DBIT<", "<CdtDbtInd>CRDT<", StringComparison.Ordinal)
                .Replace(Between(line, "<AcctSvcrRef>"), "back-1", StringComparison.Ordinal)
                .Replace(Between(line, "<DtTm>"), $"{cameBack.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}", StringComparison.Ordinal), StringComparison.Ordinal);
        };
        Assert.Equal("returned", await stage.TurnAsync(payment, TimeSpan.FromHours(1)));

        await payer.Browser.UnlockAsync();
        await recipient.Browser.UnlockAsync();
        foreach (var person in (Person[])[payer, recipient])
        {
            var read = (await person.Browser.GetAsync($"/payments/{payment}")).Body;
            Assert.Equal(("returned", cameBack, 75_000), (read.GetProperty("state").GetString(), read.GetProperty("backAt").GetDateTimeOffset(), read.GetProperty("amountBack").GetInt64()));
            Assert.InRange(read.GetProperty("leftAt").GetDateTimeOffset() - read.GetProperty("at").GetDateTimeOffset(), -5 * Second, 5 * Second);
        }

        Assert.Equal("sending settled returned", await stage.StepsAsync(payment));
        Assert.Equal(
            [
                "sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "settled: bank/jasmine/pending +75000, bank/jasmine/final -75000",
                "returned: bank/cloud/pending -75000, bank/jasmine/final +75000",
            ],
            await stage.LedgerAsync(payment));
        Assert.Equal("", await stage.ReportsAsync(payment));
    }

    /// <summary>A bank whose clock is wrong doesn't get to tell people that their money left last year.</summary>
    [Theory]
    [InlineData("0001-01-01T00:00:00+03:00")] // ISO allows it, and .NET has no room for it
    [InlineData("2020-01-01T00:00:00Z")]
    [InlineData("2099-01-01T00:00:00Z")]
    public async Task A_time_that_cannot_be_is_not_shown(string booked)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 100);
        stage.Messenger.Changes = said => LineIn(said) is { } line ? said.Replace(Between(line, "<DtTm>"), booked, StringComparison.Ordinal) : said;

        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));

        Assert.Equal(stage.Clock.GetUtcNow(), (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("leftAt").GetDateTimeOffset());
    }

    /// <summary>The bank has booked another amount than it was told to. That is its mistake, and nobody may call it finished.</summary>
    [Fact]
    public async Task Lines_that_do_not_fit_the_payment_end_nothing_and_are_reported()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        stage.Messenger.Changes = said => LineIn(said) is { } line ? said.Replace(line, line.Replace(">500.00<", ">50.00<", StringComparison.Ordinal), StringComparison.Ordinal) : said;

        Assert.Equal("checking", await stage.TurnAsync(payment, 10 * Second));
        Assert.Equal("LinesDoNotFit", await stage.ReportsAsync(payment));

        stage.Messenger.Changes = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second)); // an answer that fits still counts
    }

    /// <summary>
    /// Something goes wrong inside of Payzo, each time that it asks about this payment. The turn ends in the middle, and people
    /// have to hear of the payment all the same.
    /// </summary>
    [Fact]
    public async Task Whatever_goes_wrong_while_asking_people_hear_of_a_payment_that_takes_too_long()
    {
        var banks = new BanksInBetween { Asks = (_, _) => throw new InvalidOperationException("This is broken.") };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);

        foreach (var (minutes, reports) in ((int, string)[])[(0, ""), (14, ""), (1, "NoAnswer"), (60, "NoAnswer")])
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => stage.TurnAsync(payment, minutes * Minute));
            Assert.Equal((minutes, reports), (minutes, await stage.ReportsAsync(payment)));
        }

        banks.Asks = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute)); // it was asked about again and again
    }

    /// <summary>
    /// Each answer is signed, and about something else than what it answers. Nobody believes it, and people have to look at it.
    /// What the others say still counts.
    /// </summary>
    [Theory]
    [InlineData("the order", "completed")]
    [InlineData("the question to the payer's bank", "sending")]
    [InlineData("the question to the recipient's bank", "settled")]
    public async Task An_answer_about_something_else_is_reported(string answerTo, string state)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 50_000);
        if (answerTo == "the order")
        {
            stage.Messenger.OrderChanges = AboutAnother;
        }
        else
        {
            // The recipient's bank has no status to give, and the line that came in.
            var fromPayer = answerTo == "the question to the payer's bank";
            stage.Messenger.Changes = said =>
                said.Contains("<TxSts>", StringComparison.Ordinal) ? OnlyLeft(fromPayer ? AboutAnother(said) : said)
                : !fromPayer && said.Contains("<CdtDbtInd>CRDT<", StringComparison.Ordinal) ? AboutAnother(said)
                : said;
        }

        Assert.Equal(state, await stage.TurnAsync(payment));
        Assert.Equal("AnswerDoesNotFit", await stage.ReportsAsync(payment));

        static string AboutAnother(string said) =>
            said.Replace("EndToEndId>", "EndToEndId>1", StringComparison.Ordinal).Replace("</EndToEndId>1", "</EndToEndId>", StringComparison.Ordinal)
                .Replace("</OrgnlEndToEndId>1", "</OrgnlEndToEndId>", StringComparison.Ordinal);
    }

    /// <summary>The money arrived, and a part of it is back already when Payzo first hears of that. The payment has its ending, and #36 books the rest.</summary>
    [Fact]
    public async Task What_people_have_to_look_at_is_reported_also_when_the_payment_ends()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = said => LineIn(said) is { } line && line.Contains("<CdtDbtInd>DBIT<", StringComparison.Ordinal)
            ? said.Replace(line, line + line
                .Replace("<CdtDbtInd>DBIT<", "<CdtDbtInd>CRDT<", StringComparison.Ordinal)
                .Replace(">750.00<", ">300.00<", StringComparison.Ordinal)
                .Replace(Between(line, "<AcctSvcrRef>"), "back-1", StringComparison.Ordinal), StringComparison.Ordinal)
            : said;

        Assert.Equal("completed", await stage.TurnAsync(payment));
        Assert.Equal("CameBackAfterTheEnd", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// The payer's bank only knows that the money has left. So Payzo asks the recipient's bank too, and together they say that it
    /// arrived.
    /// </summary>
    [Fact]
    public async Task The_recipients_bank_is_asked_whether_the_money_is_there()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = OnlyLeft;

        Assert.Equal("completed", await stage.TurnAsync(payment));
        Assert.Equal(["jasmine", "cloud"], stage.Messenger.AllQuestions.Select(question => PaymentQuestion.Read(question).Bank));
        Assert.Equal("sending completed", await stage.StepsAsync(payment));
    }

    /// <summary>
    /// The bank gives no permission any more, and this copy believes that nothing has gone out. While it was finding that out,
    /// another copy has sent the payment. So it isn't refused.
    /// </summary>
    [Fact]
    public async Task While_another_copy_is_sending_nobody_says_that_nothing_was_sent()
    {
        var banks = new BanksInBetween();
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        banks.Sends = async order =>
        {
            Assert.True(await stage.MayGoOutAsync(order.Id));
            return SendOutcome.NoPermission;
        };

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Equal(["sending: bank/jasmine/pending -50000, bank/jasmine/pending +50000"], await stage.LedgerAsync(payment));
    }

    /// <summary>
    /// Two copies ask about the same settled payment. While the first one waits, the other one hears that the money arrived. Then the
    /// first one gets an older answer. An ending stays an ending.
    /// </summary>
    [Fact]
    public async Task An_answer_from_before_the_end_changes_nothing()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Changes = LeftAndNothingElse;
        Assert.Equal("settled", await stage.TurnAsync(payment));

        stage.Messenger.Changes = null;
        stage.Messenger.Questions = async (bring, _) =>
        {
            stage.Messenger.Questions = Messenger.Through;
            await stage.AskAsync($"update payments.payments set next_at = approved_at where id = '{payment}'");
            await stage.CarryAsync(payment);
            Assert.Equal("completed", await stage.StateAsync(payment));

            stage.Messenger.Changes = said => said.Replace("<TxSts>ACCC<", "<TxSts>RJCT<", StringComparison.Ordinal); // so it is being checked again
            return await bring();
        };

        Assert.Equal("completed", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal("sending settled completed", await stage.StepsAsync(payment));
        Assert.Equal("completed", await payer.StateAsync(payment));
    }

    /// <summary>
    /// The first turn is still waiting for the bank when the ten seconds are over. Another one starts at that moment, only to say
    /// that we are checking. What the first one hears after that still counts, from the next turn on.
    /// </summary>
    [Fact(Timeout = 60_000)]
    public async Task After_ten_seconds_the_person_reads_that_we_are_checking_also_while_a_turn_is_waiting()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        var (isWaiting, goOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        stage.Messenger.Questions = async (bring, _) =>
        {
            stage.Messenger.Questions = Messenger.Lost;
            isWaiting.SetResult();
            await goOn.Task;
            return await bring();
        };

        var first = stage.CarryAsync(payment);
        await isWaiting.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal("sending", await stage.TurnAsync(payment, 9 * Second));
        Assert.Equal("checking", await stage.TurnAsync(payment, Second));

        goOn.SetResult();
        await first;
        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal("completed", (await stage.WaitAsync(payment, 5 * Minute))[^1].State);
        Assert.Equal("sending checking completed", await stage.StepsAsync(payment));
    }

    /// <summary>A copy that is stopped for a new release gives back what it was doing, so that nobody waits for it.</summary>
    [Fact]
    public async Task A_copy_that_is_stopped_while_it_waits_for_a_bank_leaves_the_payment_to_others_at_once()
    {
        var database = await server.NewDatabaseAsync("payzo_released");
        var waiting = new TaskCompletionSource();
        using var unused = ECDsa.Create();
        var messenger = new Messenger
        {
            BankKey = unused,
            Orders = async (_, cancellationToken) =>
            {
                waiting.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("Nobody gets here.");
            },
        };
        await using var stopping = server.StartCarrying(database, services: services => Stage.Listen(services, messenger), settings: ("Banks:Patience", "00:00:10"));
        var (payer, recipient) = (await server.NewPersonAsync(copy: stopping.Http), await server.NewPersonAsync(copy: stopping.Http));
        var payment = await payer.PayAsync(recipient, 50_000);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await stopping.DisposeAsync();
        Assert.Equal("True", await server.AskAsync("select next_at <= now() from payments.payments", "payzo_released"));

        await using var next = server.StartCarrying(database);
        await (payer with { Browser = payer.Browser.Copy(next.Http) }).UntilAsync(payment, "completed");
        Assert.Equal(24_950_000, await server.MoneyAsync(payer));
    }

    /// <summary>
    /// One bank takes every message and never answers, and many people pay from it. Their payments have to wait, and those from
    /// other banks don't.
    /// </summary>
    [Fact]
    public async Task A_silent_bank_does_not_hold_up_payments_from_other_banks()
    {
        var database = await server.NewDatabaseAsync("payzo_silent");
        using var unused = ECDsa.Create();
        var messenger = new Messenger { BankKey = unused, SilentBank = "jasmine" };
        await using var copy = server.StartCarrying(
            database, services: services => Stage.Listen(services, messenger),
            settings: [("Banks:Patience", "00:00:10"), ("Payments:AtOnceAtOneBank", "2"), ("Payments:KeptForNewPayments", "1")]);
        var (silent, payer, recipient) =
            (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync("cloud", copy.Http), await server.NewPersonAsync("cloud", copy.Http));
        for (var amount = 1; amount <= 8; amount++)
        {
            await silent.PayAsync(recipient, amount);
        }

        await payer.UntilAsync(await payer.PayAsync(recipient, 50_000), "completed"); // the others would have needed 40 seconds first

        Assert.Equal(3, messenger.AllOrders.Length); // two from the silent bank, and this one
    }

    /// <summary>
    /// The payer's bank answers at once, and can only say that the money has left. The recipient's bank never answers. Whoever
    /// waits for that one must not stand in the way of others who pay from the first one.
    /// </summary>
    [Fact]
    public async Task A_silent_bank_of_recipients_does_not_hold_up_the_payers_bank()
    {
        var database = await server.NewDatabaseAsync("payzo_silent_there");
        using var key = Stage.BankKeyOf(server);
        var messenger = new Messenger { BankKey = key, SilentBank = "cloud", Changes = said => said.Contains(">cloud<", StringComparison.Ordinal) ? OnlyLeft(said) : said };
        await using var copy = server.StartCarrying(
            database, services: services => Stage.Listen(services, messenger),
            settings: [("Banks:Patience", "00:00:10"), ("Payments:AtOnceAtOneBank", "2"), ("Payments:KeptForNewPayments", "1")]);
        var (payer, there, other) =
            (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync("cloud", copy.Http), await server.NewPersonAsync(copy: copy.Http));
        for (var amount = 1; amount <= 8; amount++)
        {
            await payer.PayAsync(there, amount);
        }

        await other.UntilAsync(await other.PayAsync(payer, 50_000), "completed"); // the others would have needed 40 seconds first

        Assert.Contains(messenger.AllQuestions, question => PaymentQuestion.Read(question).Bank == "cloud");
    }

    /// <summary>
    /// Many payments wait for a bank that is slow. Those that were sent can wait longer, because the bank has them. A new one can
    /// come too late.
    /// </summary>
    [Fact]
    public async Task A_payment_that_was_never_sent_finds_a_place_when_those_that_were_have_to_wait()
    {
        const string name = "payzo_places";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.StartCarrying(database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var places = copy.Services.GetRequiredService<BankPlaces>();
        var others = new List<BankPlaces.Place>();
        while (places.TryTake("jasmine", isNew: false) is { } place)
        {
            others.Add(place);
        }

        // It was sent before, and now it is time to ask about it.
        var old = await payer.PayAsync(recipient, 100);
        await payer.UntilAsync(old, "completed");
        await server.AskAsync($"update payments.payments set state = 'checking', next_at = approved_at where id = '{old}'", name);

        await payer.UntilAsync(await payer.PayAsync(recipient, 200), "completed");
        Assert.Equal("True", await server.AskAsync($"select next_at = approved_at from payments.payments where id = '{old}'", name)); // nobody has taken it

        others.ForEach(place => place.Dispose());
        for (var i = 0; i < 200 && await server.AskAsync($"select next_at = approved_at from payments.payments where id = '{old}'", name) == "True"; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal("False", await server.AskAsync($"select next_at = approved_at from payments.payments where id = '{old}'", name));
    }

    /// <summary>
    /// The usual outage: nobody gets as far as a token from the gateway, so nothing ever goes out. After five minutes it is too late
    /// for the payments from before. They must not take the places of one that can still be sent.
    /// </summary>
    [Fact]
    public async Task In_a_long_outage_a_payment_that_can_still_be_sent_finds_a_place()
    {
        const string name = "payzo_outage";
        var (tried, asked, silence) = (new ConcurrentQueue<Guid>(), new ConcurrentQueue<Guid>(), new TaskCompletionSource<BankReply>());
        var banks = new BanksInBetween
        {
            Sends = order =>
            {
                tried.Enqueue(order.Id);
                return Task.FromResult(SendOutcome.Unclear);
            },
            Asks = (_, _) => Task.FromResult(new BankReply(Answer: null)),
        };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.StartCarrying(await server.NewDatabaseAsync(name), clock, services => PutBetween(services, banks));
        var recipient = await server.NewPersonAsync(copy: copy.Http);
        Person[] payers = [await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http)];
        var late = await server.NewPersonAsync(copy: copy.Http);
        clock.Advance(Minute); // ten PINs a minute
        foreach (var payer in payers)
        {
            for (var amount = 1; amount <= 10; amount++)
            {
                await payer.PayAsync(recipient, amount);
            }
        }

        await UntilAsync(() => tried.Distinct().Count() == 20);
        Assert.Equal("20", await server.AskAsync("select count(*) from payments.payments where sent_at is null and heard_at is null", name));

        // From now on whoever asks waits for as long as they have patience.
        banks.Asks = (order, _) =>
        {
            asked.Enqueue(order.Id);
            return silence.Task;
        };
        clock.Advance(6 * Minute);
        await UntilAsync(() => asked.Count >= 12);

        await late.Browser.UnlockAsync();
        var payment = await late.PayAsync(recipient, 50_000);

        await UntilAsync(() => tried.Contains(payment));
        Assert.Equal(12, asked.Except([payment]).Count()); // the last four places are still for others like it
        silence.SetResult(new(Answer: null));
    }

    /// <summary>
    /// A bank that is only slow: its payments went out, and nobody has heard of them yet. The instruction may have got lost, so
    /// these can come too late as well, and the last places are for them too. But one that never went out goes first, because the
    /// bank may have the others already.
    /// </summary>
    [Fact]
    public async Task At_a_slow_bank_what_never_went_out_is_first_and_what_may_have_got_lost_is_next()
    {
        const string name = "payzo_slow";
        var (tried, asked, silence) = (new ConcurrentQueue<Guid>(), new ConcurrentQueue<Guid>(), new TaskCompletionSource<SendOutcome>());
        var banks = new BanksInBetween
        {
            Sends = order =>
            {
                tried.Enqueue(order.Id);
                return silence.Task;
            },
            Asks = (order, _) =>
            {
                asked.Enqueue(order.Id);
                return Task.FromResult(new BankReply(Answer: null));
            },
        };
        await using var copy = server.StartCarrying(await server.NewDatabaseAsync(name), new FakeTimeProvider(DateTimeOffset.UtcNow), services => PutBetween(services, banks));
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var places = copy.Services.GetRequiredService<BankPlaces>();
        var others = new Stack<BankPlaces.Place>();
        while (places.TryTake("jasmine", isNew: true) is { } place)
        {
            others.Push(place);
        }

        // Each has waited longer than the one after it.
        var (known, lost, unsent) = (await payer.PayAsync(recipient, 1), await payer.PayAsync(recipient, 2), await payer.PayAsync(recipient, 3));
        await server.AskAsync($"update payments.payments set sent_at = approved_at, heard_at = approved_at, next_at = approved_at - interval '2 minutes' where id = '{known}'", name);
        await server.AskAsync($"update payments.payments set sent_at = approved_at, next_at = approved_at - interval '1 minute' where id = '{lost}'", name);

        others.Pop().Dispose();
        await UntilAsync(() => !tried.IsEmpty);
        Assert.Equal([unsent], tried);
        others.Pop().Dispose();
        await UntilAsync(() => tried.Count > 1);
        Assert.Equal([unsent, lost], tried);

        // The bank has shown that it has the third one, so that one can wait.
        others.Pop().Dispose();
        await Task.Delay(2 * Second, TestContext.Current.CancellationToken);
        Assert.Empty(asked);
        while (others.TryPop(out var place))
        {
            place.Dispose();
        }

        await UntilAsync(() => asked.Contains(known));
        silence.SetResult(SendOutcome.Unclear);
    }

    /// <summary>
    /// Several banks share one connection. After too many failures, the circuit breaker sends nothing more to a bank for a while. It
    /// has to be only that one.
    /// </summary>
    [Fact]
    public async Task When_nothing_is_sent_to_a_broken_bank_the_others_behind_the_same_gateway_go_on()
    {
        await using var stage = Stage.Build(server, breaksAfter: 2);
        var (payer, other, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"), await stage.NewPersonAsync("cloud"));
        stage.Messenger.UnreachableBank = "jasmine";
        var stuck = await payer.PayAsync(recipient, 100);
        await stage.TurnAsync(stuck);
        await stage.TurnAsync(stuck, 2 * Second);
        var tried = stage.Messenger.AllQuestions.Length + stage.Messenger.AllOrders.Length;
        await stage.TurnAsync(stuck, 2 * Second);
        Assert.Equal(tried, stage.Messenger.AllQuestions.Length + stage.Messenger.AllOrders.Length); // the breaker is open

        Assert.Equal("completed", await stage.TurnAsync(await other.PayAsync(recipient, 50_000)));
    }

    [Theory]
    [InlineData("00:10:00")] // the last instruction can still arrive
    [InlineData("00:00:30")]
    [InlineData("nonsense")]
    public async Task The_server_refuses_times_with_which_a_payment_could_be_called_refused_too_early(string unknownCountsAfter)
    {
        var printed = await server.RefusesToStartAsync(("Banks:Gateways:0:Times:UnknownCountsAfter", unknownCountsAfter));

        Assert.Contains("UnknownCountsAfter", printed, StringComparison.Ordinal);
    }

    private static void PutBetween(IServiceCollection services, BanksInBetween banks) =>
        services.AddScoped<IBankPayments>(provider => banks.Around(ActivatorUtilities.CreateInstance<BankPayments>(provider)));

    /// <summary>Waits for something that the server does by itself.</summary>
    private static async Task UntilAsync(Func<bool> isSo, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(isSo))] string what = "")
    {
        for (var i = 0; !isSo(); i++)
        {
            Assert.True(i < 400, $"This didn't happen: {what}");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>What the payer's bank would say if it heard nothing from the other one.</summary>
    private static string OnlyLeft(string said) => said.Replace("<TxSts>ACCC<", "<TxSts>ACSC<", StringComparison.Ordinal);

    /// <summary>The same, and the recipient's bank doesn't have it yet.</summary>
    private static string LeftAndNothingElse(string said) => WithoutLine(OnlyLeft(said), "CRDT");

    /// <summary>The first line in a bank's answer.</summary>
    private static string? LineIn(string said) => said.Contains("<Ntry>", StringComparison.Ordinal) ? $"<Ntry>{Between(said, "<Ntry>")}</Ntry>" : null;

    /// <param name="direction">Such as CRDT, for what came in.</param>
    private static string WithoutLine(string said, string direction) =>
        LineIn(said) is { } line && line.Contains($"<CdtDbtInd>{direction}<", StringComparison.Ordinal) ? said.Replace(line, "", StringComparison.Ordinal) : said;

    /// <summary>Between the two tags, without what is inside of them.</summary>
    private static string Between(string text, string tag) => text.Split(tag)[1].Split(tag.Replace("<", "</", StringComparison.Ordinal))[0];

    /// <summary>
    /// Gives somebody an account at the other bank, as if they had linked it there. In this setting that bank doesn't answer, so
    /// they can't do it themselves.
    /// </summary>
    private async Task<Person> MoveToCloudAsync(Stage stage, Person person)
    {
        await using var usual = server.Start(settings: server.QuietDatabase);
        await stage.RemoveAccountAsync(person);
        var browser = person.Browser.Copy(usual.Http);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank, "cloud")).Status);
        return person with
        {
            Account = (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetGuid(),
            AccountNumber = await server.AskAsync(
                $"select number from core.accounts join core.people on id = person_id where phone_number = '{person.Phone}' and accounts.bank = 'cloud'", "test_bank_core"),
        };
    }

    /// <summary>A bank that has taken the order and hasn't decided yet.</summary>
    private sealed class Undecided(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => Task.FromResult(new BookingAnswer(BookingOutcome.TooLate));
    }
}
