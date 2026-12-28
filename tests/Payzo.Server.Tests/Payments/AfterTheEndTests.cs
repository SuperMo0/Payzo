using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Tests.Accounts;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What Payzo does when a bank says something about a payment that has ended (ADR 0005). The ending stays, whatever the banks say, and so do the
/// books. But people hear of money that moved since, and of whatever contradicts the ending.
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

    private async Task SayThatItCameBackAsync(Stage stage, Guid payment, Person payer) => Assert.Equal(
        HttpStatusCode.NoContent,
        (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))))).Status);
}
