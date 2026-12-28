using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Tests.Accounts;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What Payzo does when a bank says something about a payment that has ended (ADR 0005). The ending stays, whatever the banks say, and people hear of
/// what contradicts it. <see cref="MoneyBackTests"/> has the money that comes back after a payment was completed.
/// </summary>
public sealed class AfterTheEndTests(PayzoServer server)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly Wish NeverSaysThatMoneyArrived = new(SaysArrived: false);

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

        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Equal(["came-back", "left-again"], (await stage.LedgerAsync(payment))[2..].Select(entry => entry.Split(':')[0]));
    }

    /// <summary>
    /// Money of a payment comes back days after it was called "sent", in two parts. The ending stays. Each part is noted and booked once, however often the
    /// bank says it and however often Payzo asks. Everything fits, so nobody has to look at it.
    /// </summary>
    [Fact]
    public async Task What_comes_back_after_the_end_is_noted_and_booked_once()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        stage.Clock.Advance(TimeSpan.FromDays(3));

        await stage.SendBackAsync(payment, 300);
        for (var i = 0; i < 3; i++)
        {
            await SayThatItCameBackAsync(stage, payment, payer);
            Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        }

        Assert.Equal("Payer -75000, Payer 30000, Recipient -30000, Recipient 75000", await LinesAsync(stage, payment)); // at each of the two banks it is a line of its own
        await stage.SendBackAsync(payment, 100);
        await SayThatItCameBackAsync(stage, payment, payer);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));

        Assert.Equal("Payer -75000, Payer 10000, Payer 30000, Recipient -30000, Recipient -10000, Recipient 75000", await LinesAsync(stage, payment));
        Assert.Equal(["sending", "completed", "came-back", "left-again", "came-back", "left-again"], (await stage.LedgerAsync(payment)).Select(entry => entry.Split(':')[0]));
        Assert.DoesNotContain(stage.Log.All, line => line.StartsWith($"Payment {payment} needs people", StringComparison.Ordinal));
        Assert.Equal("", await stage.ReportsAsync(payment));
        Assert.Equal("sending completed", await stage.StepsAsync(payment));
        await payer.Browser.UnlockAsync();
        Assert.Equal("completed", await payer.StateAsync(payment));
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

        Assert.Equal("refused", await stage.TurnAsync(payment, Minute));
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

        Assert.Equal("refused", await stage.TurnAsync(payment, Minute));
        Assert.NotEmpty(stage.Messenger.AllQuestions);
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
        Assert.Equal("Contradiction", await stage.ReportsAsync(payment)); // no bank can know of a payment that never went out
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
        var before = await LinesAsync(stage, payment);
        Assert.Equal("Payer -75000, Recipient 75000", before);

        var invented = await stage.ArrivedAsync(server, payment, recipient) with { Bank = "jasmine", Account = payer.AccountNumber, Amount = "300.00", Line = "invented", WhyBack = "AC04" };
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(invented)))).Status);
        Assert.Equal(before, await LinesAsync(stage, payment));
        await stage.TurnAsync(payment, Minute);

        Assert.Equal(before, await LinesAsync(stage, payment));
        Assert.Equal("", await stage.ReportsAsync(payment));
        await using var connection = new NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var question = new NpgsqlCommand(
            "select concat_ws(' ', has_table_privilege('payments.lines', 'INSERT'), has_any_column_privilege('payments.lines', 'UPDATE'), has_table_privilege('payments.lines', 'DELETE'))", connection);
        Assert.Equal("t f f", await question.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<PostgresException>(() => stage.AskAsync($"delete from payments.lines where payment_id = '{payment}'")); // also for the owner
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
        var place = copy.Services.GetRequiredService<BankPlaces>().TryTake("jasmine", PlaceFor.Open)!; // somebody waits there, and there is room for two more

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
    /// The usual payment. The payer's bank says that the money has arrived, so nobody asks the other one. Then both banks tell Payzo what they have
    /// done. However many messages that is, it is one more round of questions, a minute after the first one that says something new. It brings the
    /// line of the other bank. After that, only another line is news: the same money under another reference could be there a second time.
    /// </summary>
    [Fact]
    public async Task What_banks_say_about_a_payment_that_went_well_is_one_more_round_of_questions()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        Assert.Equal("Payer -75000", await LinesAsync(stage, payment));
        var arrived = await stage.ArrivedAsync(server, payment, recipient);
        var left = arrived with { Bank = "jasmine", Account = payer.AccountNumber, Way = "DBIT", Line = await stage.AskAsync($"select reference from payments.lines where payment_id = '{payment}'") };

        await TellAsync(BankNews.MoneyMoved, BankNews.Write(left)); // the ending was booked with this line
        Assert.Equal(0, await stage.AskedForAsync(payment, TimeSpan.FromHours(1)));

        await TellAsync(BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "ACCC"));
        Assert.Equal(0, await stage.AskedForAsync(payment, 30 * Second));
        await TellAsync(BankNews.MoneyMoved, BankNews.Write(arrived));
        Assert.Equal(0, await stage.AskedForAsync(payment, 30 * Second));
        Assert.Equal(2, await stage.AskedForAsync(payment, TimeSpan.FromHours(1))); // one for each bank
        Assert.Equal("Payer -75000, Recipient 75000", await LinesAsync(stage, payment));

        await TellAsync(BankNews.MoneyMoved, BankNews.Write(arrived));
        Assert.Equal(0, await stage.AskedForAsync(payment, TimeSpan.FromHours(1)));
        await TellAsync(BankNews.MoneyMoved, BankNews.Write(arrived with { Line = "another" }));
        Assert.Equal(2, await stage.AskedForAsync(payment, TimeSpan.FromHours(1)));
        Assert.Equal(("completed", ""), (await stage.StateAsync(payment), await stage.ReportsAsync(payment)));

        // It is the bank's word, also if nobody needed it, so all of it is kept.
        async Task TellAsync(string kind, string text)
        {
            var message = stage.Sign(server, kind, text);
            Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(message)).Status);
            Assert.Equal($"fits {payment}", await stage.KeptOfAsync(message));
        }
    }

    /// <summary>
    /// The payment ends, and then a bank answers something that can't be true together with the ending, or that nobody understands. No ending changes.
    /// People hear of it, once for each payment and reason, however often a bank says it.
    /// </summary>
    [Fact]
    public async Task Whatever_does_not_go_with_an_ending_is_reported_once()
    {
        var (left, arrived) = (new LineAtBank("left", -75_000), new LineAtBank("arrived", 75_000));
        // What the payer's bank says and shows, and what the recipient's bank shows: at the end, and when a bank has spoken after it.
        (string What, PaymentAtBank Here, LineAtBank[] There, PaymentAtBank HereLater, LineAtBank[] ThereLater, string Seen)[] cases =
        [
            ("nothing is new", Says(BankSays.Arrived, left), [], Says(BankSays.Arrived, left), [arrived], "completed "),
            ("it was refused, and now the money has left", Says(BankSays.Refused), [], Says(BankSays.Settled), [], "refused Contradiction"),
            ("it was refused, and now the bank is still at it", Says(BankSays.Refused), [], Says(BankSays.NotDone), [], "refused Contradiction"),
            ("it arrived, and now it is refused, and the money is still gone", Says(BankSays.Arrived, left), [], Says(BankSays.Refused, left), [arrived], "completed Contradiction"),
            ("it arrived, and now it is stuck", Says(BankSays.Arrived, left), [], Says(BankSays.Blocked, left), [arrived], "completed Blocked"),
            ("it arrived, and now nobody understands the bank", Says(BankSays.Arrived, left), [], Says(BankSays.Unknown, left), [arrived], "completed UnknownCode"),
            ("the same line has another amount now", Says(BankSays.Arrived, left), [], Says(BankSays.Arrived, left with { Amount = -750_000 }), [arrived], "completed Contradiction"),
            ("a part that came back has another amount now", Says(BankSays.Settled, left, new("back", 100)), [arrived], Says(BankSays.Settled, left, new("back", 200)), [arrived], "completed Contradiction"),
            // The payer's bank may only need a while. People hear of that after a week (MoneyBackTests).
            ("it had left the other account again when the payment ended", Says(BankSays.Settled, left), [arrived, new("again", -75_000)], Says(BankSays.Settled, left), [arrived, new("again", -75_000)], "completed "),
        ];
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));

        var seen = new List<(string, string)>();
        foreach (var (what, here, there, hereLater, thereLater, _) in cases)
        {
            Answer(here, there);
            await payer.Browser.UnlockAsync(); // time has passed since the one before
            var payment = await payer.PayAsync(recipient, 75_000);
            await stage.TurnAsync(payment);
            Answer(hereLater, thereLater);
            for (var i = 0; i < 2; i++)
            {
                await stage.Http.TellAsync(stage.Sign(server, BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "ACCC")));
                await stage.TurnAsync(payment, Minute);
            }

            var reports = await stage.ReportsAsync(payment);
            seen.Add((what, $"{await stage.StateAsync(payment)} {reports}"));
            Assert.Equal(reports.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, stage.Log.All.Count(line => line.StartsWith($"Payment {payment} needs people", StringComparison.Ordinal)));
        }

        Assert.Equal(cases.Select(one => (one.What, one.Seen)), seen);

        // No bank gives two payments a line with the same name.
        void Answer(PaymentAtBank here, LineAtBank[] there) => banks.Asks = (order, side) =>
        {
            var answer = side == PaymentSide.Payer ? here : Says(BankSays.NotDone, there);
            return Task.FromResult<BankReply>(new(answer with { Lines = [.. answer.Lines.Select(line => line with { Reference = $"{line.Reference}-{order.Id}" })] }));
        };

        static PaymentAtBank Says(BankSays says, params LineAtBank[] lines) => new(IsKnown: true, says, WhyRefused.Other, Code: null, lines);
    }

    /// <summary>
    /// The recipient's bank says that something happened, and then answers nothing. Payzo doesn't forget that it has to ask. But nobody is waiting for
    /// this payment, and the payer's bank answers each time although it has nothing to do with it. So Payzo asks every hour (here every six), and gives up after a week. Then
    /// people hear of it. A new message begins all of that anew.
    /// </summary>
    [Fact]
    public async Task While_a_bank_is_silent_Payzo_asks_about_an_ended_payment_every_hour_and_for_a_week()
    {
        await using var stage = Stage.Build(server, controls: true, settings:
            [("Banks:Gateways:0:Times:AskAtFirstEvery", "00:00:10"), ("Banks:Gateways:0:Times:AskThenEvery", "00:30:00"), ("Banks:Gateways:0:Times:AskAfterADayEvery", "06:00:00")]);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        stage.Clock.Advance(TimeSpan.FromDays(30));
        await stage.SendBackAsync(payment, 300);
        stage.Messenger.UnreachableBank = "cloud";
        await SayThatItWentAwayAsync();

        Assert.Equal(0, await stage.AskedForAsync(payment, 59 * Second, "jasmine"));
        Assert.Equal(1, await stage.AskedForAsync(payment, TimeSpan.FromHours(6), "jasmine"));
        Assert.Equal("came-back", (await stage.LedgerAsync(payment))[^1].Split(':')[0]); // the payer's bank has it already
        Assert.Equal(27, await stage.AskedForAsync(payment, TimeSpan.FromHours((7 * 24) - 6), "jasmine"));
        Assert.Equal("", await stage.ReportsAsync(payment));

        Assert.Equal(1, await stage.AskedForAsync(payment, TimeSpan.FromDays(3), "jasmine"));
        Assert.Equal("CameBackAfterTheEnd NoAnswerAfterTheEnd", await stage.ReportsAsync(payment));

        await SayThatItWentAwayAsync();
        Assert.Equal(1, await stage.AskedForAsync(payment, TimeSpan.FromHours(6), "jasmine"));
        stage.Messenger.UnreachableBank = null;
        Assert.Equal(2, await stage.AskedForAsync(payment, TimeSpan.FromDays(3))); // both have answered, so now it is over
        Assert.Equal(("completed", "left-again"), (await stage.StateAsync(payment), (await stage.LedgerAsync(payment))[^1].Split(':')[0]));

        async Task SayThatItWentAwayAsync() => Assert.Equal(
            HttpStatusCode.NoContent,
            (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient) with { Way = "DBIT", Amount = "300.00", Line = "away" })))).Status);
    }

    /// <summary>Something goes wrong inside of Payzo each time that it asks. That must not go on for good either, and people have to hear of it.</summary>
    [Fact]
    public async Task If_asking_goes_wrong_each_time_that_ends_after_a_week_too()
    {
        var banks = new BanksInBetween();
        await using var stage = Stage.Build(server, banks: banks, settings: ("Banks:Gateways:0:Times:AskAfterADayEvery", "1.00:00:00"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.ArrivedAsync(server, payment, recipient))));
        banks.Asks = (_, _) => throw new InvalidOperationException("This is broken.");

        for (var day = 0; day <= 7; day++)
        {
            Assert.Equal((day, ""), (day, await stage.ReportsAsync(payment)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => stage.TurnAsync(payment, day == 0 ? Minute : TimeSpan.FromDays(1)));
        }

        Assert.Equal(("NoAnswerAfterTheEnd", ""), (await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));
        await stage.TurnAsync(payment, TimeSpan.FromDays(1)); // nobody asks any more
    }

    private static Task<string> LinesAsync(Stage stage, Guid payment) =>
        stage.AskAsync($"select string_agg(side || ' ' || amount, ', ' order by side, amount) from payments.lines where payment_id = '{payment}'");

    private async Task SayThatItCameBackAsync(Stage stage, Guid payment, Person payer) => Assert.Equal(
        HttpStatusCode.NoContent,
        (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))))).Status);
}
