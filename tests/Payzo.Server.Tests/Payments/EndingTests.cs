using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Every way in which a payment between two banks can go, with a test bank that was told to be difficult. Whatever it does, Payzo says only
/// what the banks have said, and the person reads what happened to their money, and why.
/// </summary>
public sealed class EndingTests(PayzoServer server)
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    /// <summary>What a new account has.</summary>
    private const long AllMoney = 25_000_000;

    /// <summary>Whoever waits for a bank that doesn't answer really waits, so not for long.</summary>
    private static readonly (string, string) Impatient = ("Banks:Patience", "00:00:01");

    private static readonly Wish NeverSaysThatMoneyArrived = new(SaysArrived: false);

    [Theory]
    [InlineData(nameof(Refusal.NotEnoughMoney), "notEnoughMoney", "RJCT AM04")]
    [InlineData(nameof(Refusal.OverLimit), "overBankLimit", "RJCT AM14")]
    [InlineData(nameof(Refusal.UnknownAccount), "accountNotUsable", "RJCT AC03")]
    public async Task A_bank_that_refuses_is_believed_and_the_payer_reads_why(string refusal, string reason, string code)
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient, other) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"), await stage.NewPersonAsync("jasmine"));
        await stage.TellBankAsync(payer, new(Refuses: Enum.Parse<Refusal>(refusal)));

        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("refused", await stage.TurnAsync(payment));

        var read = (await payer.Browser.GetAsync($"/payments/{payment}")).Body;
        Assert.Equal(("refused", reason), (read.GetProperty("state").GetString(), read.GetProperty("reason").GetString()));
        Assert.Equal(code, await stage.AskAsync($"select bank_code from payments.steps where payment_id = '{payment}' and state = 'refused'"));
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Equal(
            ["sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "refused: bank/jasmine/pending +75000, bank/cloud/pending -75000"], await stage.LedgerAsync(payment));

        // Nobody else at this bank notices anything, and neither does the payer once the bank is itself again.
        Assert.Equal("completed", await stage.TurnAsync(await other.PayAsync(recipient, 75_000)));
        await stage.TellBankAsync(payer, new());
        Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(recipient, 75_000)));
    }

    /// <summary>
    /// The account at the other bank is closed. The money has left by then, so for a while nobody knows more than that. Then it is back by
    /// itself, and the payer didn't have to chase anyone.
    /// </summary>
    [Fact]
    public async Task Money_that_the_other_bank_cannot_add_comes_back_and_the_payer_reads_why()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(GivesBack: new(AfterSeconds: 90, Reason: "AC04")));
        var payment = await payer.PayAsync(recipient, 75_000);

        Assert.Equal("settled", await stage.TurnAsync(payment));
        Assert.Equal((AllMoney - 75_000, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Equal("settled", await stage.TurnAsync(payment, 89 * Second));
        var left = (await payer.Browser.GetAsync($"/payments/{payment}")).Body;
        Assert.Equal(("settled", null, null), (left.GetProperty("state").GetString(), left.GetProperty("reason").GetString(), left.GetProperty("backAt").GetString()));

        Assert.Equal("returned", await stage.TurnAsync(payment, Minute));

        var read = (await payer.Browser.GetAsync($"/payments/{payment}")).Body;
        Assert.Equal(("returned", "accountNotUsable", 75_000), (read.GetProperty("state").GetString(), read.GetProperty("reason").GetString(), read.GetProperty("amountBack").GetInt64()));
        Assert.Equal(90 * Second, read.GetProperty("backAt").GetDateTimeOffset() - read.GetProperty("leftAt").GetDateTimeOffset());
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Equal(
            [
                "sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "settled: bank/jasmine/pending +75000, bank/jasmine/final -75000",
                "returned: bank/cloud/pending -75000, bank/jasmine/final +75000",
            ],
            await stage.LedgerAsync(payment));
        Assert.Equal(("sending settled returned", ""), (await stage.StepsAsync(payment), await stage.ReportsAsync(payment)));
    }

    /// <summary>The payer's bank knows only that the money has left, and the other one says nothing about it. ADR 0005 has every way from there.</summary>
    /// <param name="happens">What happens at the banks, one after the other.</param>
    /// <param name="states">How the payment stands after each.</param>
    [Theory]
    [InlineData("nothing", "settled", "sending settled")]
    [InlineData("the other bank says that it is there", "completed", "sending settled completed")]
    [InlineData("750.00 comes back", "returned", "sending settled returned")]
    [InlineData("400.00 comes back, 350.00 comes back", "checking returned", "sending settled checking returned")]
    [InlineData("the bank stumbles, nothing", "checking settled", "sending settled checking settled")]
    [InlineData("the bank stumbles, nothing, the other bank says that it is there", "checking settled completed", "sending settled checking settled completed")]
    public async Task Money_that_has_left_goes_every_way_there_is(string happens, string states, string steps)
    {
        await using var stage = Stage.Build(server, controls: true, settings: ("Banks:Gateways:0:Times:UsuallyArrivesWithin", "02:00:00"));
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        await stage.TellBankAsync(recipient, NeverSaysThatMoneyArrived);
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("settled", await stage.TurnAsync(payment));

        var seen = new List<string>();
        foreach (var one in happens.Split(", "))
        {
            // For one moment, the bank says that it refuses the payment, while its line still says that the money has left.
            stage.Messenger.Changes = one == "the bank stumbles" ? said => said.Replace("<TxSts>ACSC<", "<TxSts>RJCT<", StringComparison.Ordinal) : null;
            if (one == "the other bank says that it is there")
            {
                await stage.TellBankAsync(recipient, new());
            }
            else if (one.EndsWith(" comes back", StringComparison.Ordinal))
            {
                await stage.SendBackAsync(payment, decimal.Parse(one.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture));
            }

            seen.Add(await stage.TurnAsync(payment, 5 * Minute));
        }

        Assert.Equal(states, string.Join(' ', seen));
        Assert.Equal(steps, await stage.StepsAsync(payment));

        // Whatever came in between, the money left once, and what is in the books is what is in the accounts.
        var ledger = await stage.LedgerAsync(payment);
        Assert.Equal(["sending: bank/jasmine/pending -75000, bank/cloud/pending +75000", "settled: bank/jasmine/pending +75000, bank/jasmine/final -75000"], ledger[..2]);
        Assert.Equal(
            seen[^1] switch
            {
                "completed" => ["completed: bank/cloud/pending -75000, bank/cloud/final +75000"],
                "returned" => ["returned: bank/cloud/pending -75000, bank/jasmine/final +75000"],
                _ => [],
            },
            ledger[2..]);
        Assert.Equal(seen[^1] == "returned" ? AllMoney : AllMoney - 75_000, await stage.MoneyAsync(payer));
        Assert.Equal("", await stage.ReportsAsync(payment));

        // It can stay so for good. But this bank could say that the money is there, so people hear that it doesn't.
        if (seen[^1] == "settled")
        {
            Assert.Equal("settled", (await stage.WaitAsync(payment, TimeSpan.FromDays(3)))[^1].State);
            Assert.Equal("NotArrived", await stage.ReportsAsync(payment));
        }
    }

    [Fact]
    public async Task Slow_bank_alone()
    {
        await using var stage = Stage.Build(server, controls: true, settings: Impatient);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(WaitsSeconds: 200));
        var payment = await payer.PayAsync(recipient, 75_000);
        var seen = 0;
        foreach (var after in (int[])[0, 10, 189, 1, 5, 5, 60])
        {
            stage.Clock.Note($"turn begins, +{after} s");
            var state = await stage.TurnAsync(payment, after * Second);
            stage.Clock.Note($"turn ends: {state}, orders {stage.Messenger.AllOrders.Length}, questions {stage.Messenger.AllQuestions.Length}, sent_at '{await stage.ReadAsync(payment, "sent_at")}', heard_at '{await stage.ReadAsync(payment, "heard_at")}', money there {await stage.MoneyAsync(recipient) - AllMoney}");
            foreach (var line in stage.Log.All.Skip(seen).Where(line => line.Contains($"{payment}", StringComparison.Ordinal) || line.Contains("OpenIddict", StringComparison.Ordinal)))
            {
                stage.Clock.Note($"    log: {line}");
            }

            seen = stage.Log.All.Count;
        }
    }

    /// <summary>
    /// The order waits in the bank, long after everybody has given up on the call. If its turn comes in time, the money moves, and otherwise
    /// it never does. Until then nobody may say either.
    /// </summary>
    [Theory]
    [InlineData(200, "completed")]
    [InlineData(320, "refused")] // an order counts for five minutes
    public async Task A_slow_bank_is_waited_for(int seconds, string ending)
    {
        await using var stage = Stage.Build(server, controls: true, settings: Impatient);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(WaitsSeconds: seconds));
        var payment = await payer.PayAsync(recipient, 75_000);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        Assert.Equal("checking", await stage.TurnAsync(payment, 10 * Second));
        Assert.Equal("checking", await stage.TurnAsync(payment, (seconds - 11) * Second));
        Assert.Equal((AllMoney, AllMoney), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));

        stage.Clock.Advance(Second); // now it is its turn
        if (ending == "completed")
        {
            await UntilAsync(async () => await stage.MoneyAsync(recipient) > AllMoney);
        }

        Assert.Equal(ending, await stage.TurnAsync(payment, Minute));
        var moved = ending == "completed" ? 75_000 : 0;
        Assert.Equal((AllMoney - moved, AllMoney + moved), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
        Assert.Single(stage.Messenger.AllOrders); // the bank had shown that it has it
    }

    /// <summary>The bank has paid, and says nothing at all. Nobody guesses, for as long as that takes, and people are told.</summary>
    [Fact]
    public async Task A_silent_bank_leaves_the_payment_open_until_it_speaks_again()
    {
        await using var stage = Stage.Build(server, controls: true, settings: Impatient);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        await stage.TellBankAsync(payer, new(IsSilent: true));
        var payment = await payer.PayAsync(recipient, 75_000);

        Assert.Equal("sending", await stage.TurnAsync(payment));
        foreach (var later in (TimeSpan[])[10 * Second, 16 * Minute, TimeSpan.FromDays(2)])
        {
            Assert.Equal("checking", await stage.TurnAsync(payment, later));
        }

        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment));
        Assert.Equal(["sending: bank/jasmine/pending -75000, bank/cloud/pending +75000"], await stage.LedgerAsync(payment));

        await stage.TellBankAsync(payer, new());
        Assert.Equal("completed", await stage.TurnAsync(payment, Hour));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));
    }

    /// <summary>
    /// Payzo has heard nothing and sends the instruction once more. The bank has carried out the first one, and refuses the second as a
    /// repeat. For a while it says that about the payment too, and hides behind it how that stands. "Refused" would be a lie, and somebody
    /// would pay again.
    /// </summary>
    [Theory]
    [InlineData("AM05")]
    [InlineData("DUPL")]
    [InlineData("DU04")]
    public async Task A_repeat_that_the_bank_refuses_does_not_refuse_the_payment(string reason)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.AnswerLost, Messenger.Lost);
        Assert.Equal("sending", await stage.TurnAsync(payment));

        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Through, Messenger.Through);
        stage.Messenger.OrderChanges = said => Refused(said);
        stage.Messenger.Changes = said => WithoutLines(Refused(said));
        Assert.Equal("sending", await stage.TurnAsync(payment, 2 * Second));
        Assert.Equal(2, stage.Messenger.AllOrders.Length);
        Assert.Equal("checking", await stage.TurnAsync(payment, 20 * Minute));
        Assert.Equal("NoAnswer", await stage.ReportsAsync(payment)); // the reason itself is nothing unusual, only that it takes so long

        stage.Messenger.Changes = null;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient)));

        string Refused(string said) => said.Replace("<TxSts>ACCC</TxSts>", $"<TxSts>RJCT</TxSts><StsRsnInf><Rsn><Cd>{reason}</Cd></Rsn></StsRsnInf>", StringComparison.Ordinal);

        static string WithoutLines(string said) =>
            said.Contains("<Ntry>", StringComparison.Ordinal) ? said.Remove(said.IndexOf("<Ntry>", StringComparison.Ordinal), said.IndexOf("</Ntry>", StringComparison.Ordinal) + "</Ntry>".Length - said.IndexOf("<Ntry>", StringComparison.Ordinal)) : said;
    }

    /// <summary>The server stops while the bank is still silent. The next one knows nothing but what is in the database, and goes on asking.</summary>
    [Fact]
    public async Task After_a_restart_Payzo_goes_on_asking_about_a_payment_that_is_checking()
    {
        const string name = "payzo_restarted";
        var database = await server.NewDatabaseAsync(name);
        using var unused = System.Security.Cryptography.ECDsa.Create();
        var messenger = new Messenger { BankKey = unused, Orders = Messenger.AnswerLost, Questions = Messenger.Lost };
        Person payer, recipient;
        Guid payment;
        await using (var stopping = server.StartCarrying(
            database, services: services => Stage.Listen(services, messenger), settings: ("Banks:Gateways:0:Times:ClearAnswerWithin", "00:00:01")))
        {
            (payer, recipient) = (await server.NewPersonAsync(copy: stopping.Http), await server.NewPersonAsync("cloud", stopping.Http));
            payment = await payer.PayAsync(recipient, 75_000);
            await payer.UntilAsync(payment, "checking");
        }

        await using var next = server.StartCarrying(database);
        await (payer with { Browser = payer.Browser.Copy(next.Http) }).UntilAsync(payment, "completed");

        Assert.Equal((AllMoney - 75_000, AllMoney + 75_000), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
        Assert.Equal("sending checking completed", await server.StepsOfAsync(payment, name));
    }

    /// <summary>Each connection has its own times. Here the same thing happens at both: no instruction ever gets there.</summary>
    [Fact]
    public async Task Two_connections_each_keep_to_their_own_times()
    {
        await using var stage = Stage.Build(server, apart: true, settings:
        [
            ("Banks:Gateways:0:Times:ClearAnswerWithin", "00:00:03"), ("Banks:Gateways:0:Times:SendFor", "00:01:00"), ("Banks:Gateways:0:Times:UnknownCountsAfter", "00:07:00"),
            ("Banks:Gateways:1:Times:ClearAnswerWithin", "00:00:20"), ("Banks:Gateways:1:Times:SendFor", "00:03:00"), ("Banks:Gateways:1:Times:UnknownCountsAfter", "00:20:00"),
        ]);
        stage.Messenger.Orders = Messenger.Lost;
        var (atJasmine, atCloud, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"), await stage.NewPersonAsync("jasmine"));

        foreach (var (bank, payer, checking, sends, over) in ((string, Person, TimeSpan, TimeSpan, TimeSpan)[])
            [("jasmine", atJasmine, 3 * Second, Minute, 7 * Minute), ("cloud", atCloud, 20 * Second, 3 * Minute, 20 * Minute)])
        {
            await payer.Browser.UnlockAsync();
            var before = stage.Messenger.AllOrders.Length;
            var payment = await payer.PayAsync(recipient, 75_000);

            var seen = await stage.WaitAsync(payment, Hour);

            Assert.Equal((bank, checking), (bank, seen.First(turn => turn.State == "checking").At));
            Assert.Equal((bank, seen.Count(turn => turn.At < sends)), (bank, stage.Messenger.AllOrders.Length - before));
            Assert.Equal((bank, "refused"), (bank, seen[^1].State));
            Assert.InRange(seen[^1].At, over, over + Minute);
        }
    }

    private static async Task UntilAsync(Func<Task<bool>> isSo)
    {
        for (var i = 0; !await isSo(); i++)
        {
            Assert.True(i < 400, "It never happened.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
