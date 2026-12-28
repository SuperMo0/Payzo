using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// The test bank tells Payzo by itself what happens to a payment, and both are the real ones. So payments end sooner. But they never end otherwise than
/// without a single message, whatever goes wrong with those. <see cref="NewsTests"/> has what the bank does with a partner that is difficult, and
/// <see cref="BankNewsTests"/> what Payzo does with a bank that is.
/// </summary>
public sealed class BankSpeaksTests(PayzoServer server)
{
    private const string LineOut = "camt.054.001.08 DBIT";
    private const string LineIn = "camt.054.001.08 CRDT";
    private const string Ended = "pain.002.001.10 ACCC";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private enum Fate
    {
        Arrives,

        /// <summary>The bank says no at once.</summary>
        IsRefused,

        /// <summary>The bank gets to the order only after more than a minute, when Payzo has given up on the call and asks once a minute.</summary>
        IsSlow,

        /// <summary>The other bank can't add the money, and later it is back.</summary>
        ComesBack,

        /// <summary>It arrives, and after some minutes a part of it goes back.</summary>
        ComesBackAfterTheEnd,
    }

    /// <summary>
    /// This is what people get out of it. The bank carries out the order after 75 seconds. Without a message Payzo finds out when it asks the next time,
    /// two minutes after the approval.
    /// </summary>
    [Fact]
    public async Task A_payment_at_a_slow_bank_ends_seconds_after_the_bank_has_booked_it()
    {
        await using var stage = await StageAsync();
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));

        var silent = await EndsAfterAsync(new(WaitsSeconds: 75, Messages: MessageTrouble.Never));
        var told = await EndsAfterAsync(new(WaitsSeconds: 76));

        Assert.InRange(silent, 110 * Second, 125 * Second);
        Assert.InRange(told, 76 * Second, 90 * Second);

        async Task<TimeSpan> EndsAfterAsync(Wish wish)
        {
            await stage.TellBankAsync(payer, wish);
            await stage.TellBankAsync(recipient, new(Messages: wish.Messages));
            var payment = await SendAsync(stage, payer, recipient, wish);
            var began = stage.Clock.GetUtcNow();
            while (await stage.StateAsync(payment) != "completed")
            {
                Assert.True(stage.Clock.GetUtcNow() - began < 5 * Minute, "It doesn't end.");
                await stage.SpeakAsync();
                await stage.AskedForAsync(payment, Second);
            }

            return stage.Clock.GetUtcNow() - began;
        }
    }

    /// <summary>
    /// Whether the messages come once, twice, mixed up, late or never: each payment ends in the same way, with the same sums in the books. The bank's own
    /// words for each course are in the second half, so that this test can't pass because nothing came at all.
    /// Only for money that comes back after the end somebody has to speak: about a payment that has ended, Payzo asks nobody by itself (#55 will).
    /// </summary>
    [Fact]
    public async Task Whatever_goes_wrong_with_the_messages_each_payment_ends_the_same()
    {
        await using var stage = await StageAsync();
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var waits = 70; // another one for each slow order, because the stage recognises it by that

        foreach (var fate in Enum.GetValues<Fate>())
        {
            var (silent, nothing) = await FollowAsync(fate, MessageTrouble.Never);
            Assert.Empty(nothing);
            Assert.Equal(fate switch { Fate.IsRefused => "refused", Fate.ComesBack => "returned", _ => "completed" }, silent.State);

            var isBackLater = fate == Fate.ComesBackAfterTheEnd;
            var (state, ledger) = isBackLater ? ("completed", "bank/cloud/final 60, bank/jasmine/final -60") : silent;
            Assert.Equal(isBackLater ? "bank/cloud/final 100, bank/jasmine/final -100" : ledger, silent.Ledger);

            foreach (var trouble in (MessageTrouble?[])[null, MessageTrouble.Twice, MessageTrouble.MixedUp, MessageTrouble.Late])
            {
                var (told, said) = await FollowAsync(fate, trouble);
                Assert.Equal((fate, trouble, state, ledger), (fate, trouble, told.State, told.Ledger));
                Assert.DoesNotContain(said, one => one.Split(' ').Length > 2); // Payzo has taken every one
                string[] expected = fate switch
                {
                    Fate.IsRefused => ["pain.002.001.10 RJCT"],
                    Fate.ComesBack => [LineOut, LineIn, "pain.002.001.10 RJCT"],
                    Fate.ComesBackAfterTheEnd => [LineOut, LineIn, Ended, LineOut, LineIn],
                    _ => [LineOut, LineIn, Ended],
                };
                Assert.Equal(
                    $"{fate} {trouble}: {string.Join(", ", (trouble == MessageTrouble.Twice ? expected.Concat(expected) : expected).Order(StringComparer.Ordinal))}",
                    $"{fate} {trouble}: {string.Join(", ", said.Order(StringComparer.Ordinal))}");
                if ((fate, trouble) == (Fate.Arrives, MessageTrouble.MixedUp))
                {
                    Assert.Equal([Ended, LineIn, LineOut], said);
                }
            }
        }

        async Task<((string State, string Ledger) Result, string[] Said)> FollowAsync(Fate fate, MessageTrouble? trouble)
        {
            await payer.Browser.UnlockAsync(); // time has passed for this phone too
            Wish wish = fate switch
            {
                Fate.IsRefused => new(Refuses: Refusal.NotEnoughMoney),
                Fate.IsSlow => new(WaitsSeconds: ++waits),
                Fate.ComesBack => new(GivesBack: new(AfterSeconds: 45)),
                _ => new(),
            };
            wish = wish with { Messages = trouble };
            await stage.TellBankAsync(payer, wish);
            await stage.TellBankAsync(recipient, new(Messages: trouble));
            var payment = await SendAsync(stage, payer, recipient, wish);

            await LetPassAsync(80 * Second, 4 * Second);
            if (trouble == MessageTrouble.Late)
            {
                Assert.Empty(stage.SaidAbout(payment));
            }

            // Until two messages that are late have come, and Payzo has asked about each: 90 seconds, and a minute after the end.
            foreach (var (time, step) in ((TimeSpan, TimeSpan)[])[(40 * Second, 4 * Second), (3 * Minute, 10 * Second)])
            {
                await LetPassAsync(time, step);
            }

            if (fate == Fate.ComesBackAfterTheEnd)
            {
                await stage.SendBackAsync(payment, 0.40m);
                await LetPassAsync(9 * Minute, 20 * Second);
                Assert.Equal("", await stage.ReportsAsync(payment)); // all of it fits
            }

            return (
                (await stage.StateAsync(payment), await stage.AskAsync(
                    $"""
                    select string_agg(account || ' ' || total, ', ' order by account) from (
                      select account, sum(l.amount) as total from ledger.entries e join ledger.lines l on l.entry_id = e.id where e.payment_id = '{payment}' group by account having sum(l.amount) <> 0) sums
                    """)),
                stage.SaidAbout(payment));

            async Task LetPassAsync(TimeSpan time, TimeSpan step)
            {
                for (var passed = TimeSpan.Zero; passed < time; passed += step)
                {
                    if (fate == Fate.ComesBackAfterTheEnd)
                    {
                        await stage.LookThroughDaysAsync();
                    }

                    await stage.SpeakAsync();
                    await stage.AskedForAsync(payment, step);
                }
            }
        }
    }

    /// <summary>
    /// Nearly every payment ends at once, before anybody has said anything. Then come three messages, of the two banks. All of them together are one more
    /// question to each bank, a minute later, and after that it is quiet.
    /// </summary>
    [Fact]
    public async Task The_messages_about_an_ordinary_payment_cost_one_more_question_to_each_bank()
    {
        await using var stage = await StageAsync();
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));

        await stage.SpeakAsync();
        Assert.Equal(3, stage.SaidAbout(payment).Length);
        var asked = new Dictionary<string, int> { ["jasmine"] = 0, ["cloud"] = 0 };
        var before = stage.Messenger.AllQuestions.Length;
        for (var minutes = 0; minutes < 30; minutes++)
        {
            await stage.LookThroughDaysAsync();
            await stage.SpeakAsync();
            await stage.AskedForAsync(payment, Minute);
        }

        foreach (var question in stage.Messenger.AllQuestions.Skip(before))
        {
            asked[BankMessages.PaymentQuestion.Read(question).Bank]++;
        }

        Assert.Equal((1, 1), (asked["jasmine"], asked["cloud"]));
        Assert.Equal(3, stage.SaidAbout(payment).Length);
        Assert.Equal(("completed", ""), (await stage.StateAsync(payment), await stage.ReportsAsync(payment)));
    }

    private async Task<Stage> StageAsync()
    {
        const string gateway = "test_bank_gateway_speaks";
        var bank = await server.BankOfItsOwnAsync(gateway);
        await server.AskAsync("delete from gateway.day_looks", gateway); // the test before this one may have been hours ahead
        return Stage.Build(server, controls: true, speaks: bank);
    }

    /// <summary>Approves the payment, and lets Payzo take care of it once. If the bank is slow, Payzo gives up on the call as soon as the order waits there.</summary>
    private static async Task<Guid> SendAsync(Stage stage, Person payer, Person recipient, Wish wish)
    {
        var payment = await payer.PayAsync(recipient, 100);
        stage.Messenger.GivesUpAfter = wish.WaitsSeconds == 0 ? null : () => stage.Clock.IsWaitedForAsync(wish.WaitsSeconds * Second);
        await stage.CarryAsync(payment);
        stage.Messenger.GivesUpAfter = null;
        return payment;
    }
}
