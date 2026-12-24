using Npgsql;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// The database has no room for a message between Payzo and a bank, or takes forever (docs/adr/0010-kept-messages.md). Then no money moves
/// without a trace, nothing ends without a proof, and nobody pays twice because of it.
/// </summary>
public sealed class KeepingFailsTests(PayzoServer server)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>Money never moves without a trace of the order.</summary>
    [Fact]
    public async Task An_order_that_cannot_be_kept_is_not_sent_and_goes_out_as_soon_as_it_can()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_order_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order);

        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment));

        Assert.Equal("sending", await payer.StateAsync(payment));
        Assert.Empty(stage.Messenger.AllSigned);
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));

        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Single(stage.Messenger.AllOrders);
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>The bank never got it, and says so. The person reads that no money left their account.</summary>
    [Fact]
    public async Task An_order_that_could_not_be_kept_in_time_ends_as_refused()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_order_never_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order);
        for (var minute = 0; minute < 5; minute++)
        {
            await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment, minute == 0 ? TimeSpan.Zero : Minute));
        }

        Assert.Equal("checking", await stage.TurnAsync(payment, Minute)); // from now on it is too late to send it, so Payzo only asks
        await MendAsync(stage);
        var seen = await stage.WaitAsync(payment, 20 * Minute);
        await payer.Browser.UnlockAsync();

        Assert.Equal("refused", seen[^1].State);
        Assert.InRange(seen[^1].At, 15 * Minute, 16 * Minute);
        Assert.Equal("bankNotReached", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
    }

    /// <summary>The money has moved, and the bank says so. But there is no proof of what it said, so for Payzo it hasn't said it yet.</summary>
    [Fact]
    public async Task An_answer_that_cannot_be_kept_ends_nothing_until_it_can()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_answer_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, QuestionAnswer);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
        Assert.Equal("checking", await stage.TurnAsync(payment, Minute));
        Assert.Equal("checking", await stage.TurnAsync(payment, 15 * Minute));
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment)); // people hear of it

        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Single(stage.Messenger.AllOrders);
        Assert.Equal("sending checking completed", await stage.StepsAsync(payment));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// The bank has confirmed that it has the order, and that can't be kept. It ends nothing, so nothing has to wait for it. But if Payzo
    /// forgot it, a bank that loses its books could still say that it never had the payment, and the person would pay twice.
    /// </summary>
    [Fact]
    public async Task That_the_bank_has_an_order_is_remembered_also_if_its_answer_cannot_be_kept()
    {
        await using var stage = Stage.Build(server, core: right => new Undecided(right), database: await server.NewDatabaseAsync("payzo_confirmation_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Questions = Messenger.Lost;
        await BreakAsync(stage, OrderAnswer);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Contains(stage.Log.All, line => line.Contains($"{payment}", StringComparison.Ordinal) && line.Contains("couldn't be kept", StringComparison.Ordinal));

        await ForgetAsync(server, stage, payment);
        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Single(stage.Messenger.AllOrders);
    }

    /// <summary>
    /// The reply to the order got lost. The bank says that it has the payment, and that can't be kept. Later the bank loses its books. If
    /// Payzo had forgotten too, "I don't know it" would end the payment as refused, although the money has left, and the person would pay again.
    /// </summary>
    [Theory]
    [InlineData("there is no room", "payzo_known_without_room")]
    [InlineData("it takes too long", "payzo_known_too_slowly")]
    [InlineData("its number stands for another message", "payzo_known_with_old_number")]
    public async Task A_bank_that_knew_a_payment_cannot_deny_it_later_also_if_its_answer_could_not_be_kept(string why, string database)
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync(database), settings: ("Banks:Patience", "00:00:05"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        if (why == "its number stands for another message")
        {
            stage.Messenger.AnswerNumber = $"{Guid.NewGuid()}";
            stage.Messenger.Questions = Messenger.Lost;
            await stage.TurnAsync(await (await stage.NewPersonAsync()).PayAsync(recipient, 100));
        }
        else
        {
            await BreakAsync(stage, QuestionAnswer, how: why == "it takes too long" ? TakesForever : "raise exception 'There is no room.'");
        }

        var payment = await payer.PayAsync(recipient, 75_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Through);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
        stage.Messenger.AnswerNumber = null;
        if (why != "its number stands for another message")
        {
            await MendAsync(stage);
        }

        await ForgetAsync(server, stage, payment);
        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Single(stage.Messenger.AllOrders, order => order.Contains($"{payment:N}", StringComparison.Ordinal));
    }

    /// <summary>
    /// Payzo has stopped this bank meanwhile, because it forgets payments. While it is stopped, "I don't know it" ends nothing from it. Once it is
    /// allowed again, those words count again, but not for a payment that it has shown to have, also if the proof of that couldn't be kept.
    /// </summary>
    [Fact]
    public async Task A_stopped_bank_that_knew_a_payment_cannot_deny_it_and_neither_can_it_once_it_is_allowed_again()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_known_and_stopped"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = Messenger.AnswerLost;
        await BreakAsync(stage, QuestionAnswer);
        Assert.Equal("sending", await stage.TurnAsync(payment));
        await MendAsync(stage);
        await ForgetAsync(server, stage, payment);

        await using var stopped = stage.StartAgain(settings: ("Banks:Gateways:0:KeepsRules:RemembersPayments", "false"));
        Assert.Equal("checking", (await stopped.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment));

        Assert.Equal("checking", (await stage.WaitAsync(payment, Hour))[^1].State);
        Assert.Single(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// A new release goes out, and this copy of the server is stopped in the moment in which it keeps what the bank has said. That the bank has
    /// the payment is written down all the same.
    /// </summary>
    [Theory]
    [InlineData(OrderAnswer, "payzo_stopped_at_order")]
    [InlineData(QuestionAnswer, "payzo_stopped_at_question")]
    public async Task A_server_that_is_stopped_while_it_keeps_an_answer_remembers_that_the_bank_has_the_payment(string kind, string database)
    {
        await using var stage = Stage.Build(server, core: right => new Undecided(right), database: await server.NewDatabaseAsync(database));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        stage.Messenger.Orders = kind == OrderAnswer ? Messenger.Through : Messenger.AnswerLost;
        await BreakAsync(stage, kind, TakesForever);

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        var turn = stage.CarryAsync(payment, stopping.Token);
        await UntilItKeepsAsync(stage, turn);
        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn);

        await MendAsync(stage);
        await ForgetAsync(server, stage, payment);
        Assert.Equal("checking", (await stage.WaitAsync(payment, 30 * Minute))[^1].State);
        Assert.Single(stage.Messenger.AllOrders);
    }

    /// <summary>
    /// The payer's bank says that the money has left, and that is kept. What the other bank says about it can't be. So it is as if nobody had
    /// asked there, and what the first one has said still counts.
    /// </summary>
    [Fact]
    public async Task What_the_recipients_bank_says_ends_nothing_either_if_it_cannot_be_kept()
    {
        await using var stage = Stage.Build(server, apart: true, database: await server.NewDatabaseAsync("payzo_arrival_not_kept"));
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, QuestionAnswer, connection: TestBankServer.AnotherConnection);

        Assert.Equal("settled", await stage.TurnAsync(payment));
        Assert.Contains(stage.Log.All, line => line.Contains($"{payment}", StringComparison.Ordinal) && line.Contains("couldn't be kept", StringComparison.Ordinal));

        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>A database without room stays so for a while. Asking the banks more often than usual doesn't help it.</summary>
    [Theory]
    [InlineData("checking", 1, "payzo_checking_without_room")]
    [InlineData("settled", 24, "payzo_settled_without_room")]
    public async Task While_nothing_can_be_kept_nobody_asks_more_often_than_usual(string state, int hours, string database)
    {
        await using var stage = Stage.Build(server, controls: true, database: await server.NewDatabaseAsync(database));
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(SaysArrived: false));
        await stage.TellBankAsync(recipient, new(SaysArrived: false));
        stage.Messenger.Questions = state == "settled" ? Messenger.Through : Messenger.Lost;
        var payment = await payer.PayAsync(recipient, 75_000);
        await stage.TurnAsync(payment);
        Assert.Equal(state, await stage.TurnAsync(payment, 25 * Hour));
        await BreakAsync(stage, Question);

        await Assert.ThrowsAsync<PostgresException>(() => stage.TurnAsync(payment, 24 * Hour));

        var next = DateTimeOffset.Parse(await stage.ReadAsync(payment, "next_at"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(hours * Hour, next - stage.Clock.GetUtcNow());
    }

    /// <summary>
    /// A database can also be slow. Nobody waits for longer than for a bank, the order stays here, and the payment isn't locked
    /// meanwhile: the person can look at it, and another copy of the server can take a step.
    /// </summary>
    [Fact]
    public async Task Whoever_waits_until_a_message_is_kept_holds_nobody_else_up()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_slow_to_keep"), settings: ("Banks:Patience", "00:00:05"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await BreakAsync(stage, Order, TakesForever);

        var turn = stage.TurnAsync(payment);
        await UntilItKeepsAsync(stage, turn);

        // This would be an error if anybody had locked the row.
        Assert.Equal($"{payment}", await stage.AskAsync($"select id from payments.payments where id = '{payment}' for update nowait"));
        Assert.Equal("sending", await payer.StateAsync(payment));
        Assert.Equal("1", await stage.AskAsync(SleepingNow));

        Assert.Equal("sending", await turn.WaitAsync(TimeSpan.FromSeconds(20), Cancelled));
        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
        // Whoever reads the log looks for the mistake here, and not at the bank.
        Assert.Contains(stage.Log.All, line => line.Contains($"{payment}", StringComparison.Ordinal) && line.Contains("couldn't be kept", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.All, line => line.Contains("It took too long", StringComparison.Ordinal));
        await MendAsync(stage);
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
    }

    /// <summary>
    /// A number stands for one message for good. If a bank gives it to a second one, that can't be kept beside the first, so it counts
    /// for nothing.
    /// </summary>
    [Fact]
    public async Task An_answer_with_the_number_of_an_earlier_one_ends_nothing()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await stage.TellBankAsync(payer, new(WaitsSeconds: 30));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("sending", await stage.TurnAsync(payment));
        stage.Messenger.AnswerNumber = $"{Guid.NewGuid()}";
        Assert.Equal("checking", await stage.TurnAsync(payment, TimeSpan.FromSeconds(11)));

        Assert.Equal("checking", await stage.TurnAsync(payment, Minute));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer)); // the bank has said so, under the old number
        Assert.Equal("1", await stage.AskAsync($"select count(*) from banks.kept_messages where number = '{stage.Messenger.AnswerNumber}'"));

        stage.Messenger.AnswerNumber = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
    }
}
