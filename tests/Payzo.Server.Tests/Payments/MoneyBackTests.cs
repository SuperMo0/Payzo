using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Npgsql;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Migrations;
using Payzo.Server.Tests.Accounts;
using static Payzo.Server.Tests.Payments.Keeping;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Money that comes back after a payment was completed (ADR 0005). It is booked in two halves, each on the word of its own bank and each once, and what
/// a person reads follows the half that is theirs. The payment stays "completed". <see cref="AfterTheEndTests"/> has everything else that a bank can
/// say after the end.
/// </summary>
public sealed class MoneyBackTests(PayzoServer server)
{
    private const string Out = "sending: bank/jasmine/pending -75000, bank/cloud/pending +75000";
    private const string Completed = "completed: bank/jasmine/pending +75000, bank/cloud/pending -75000, bank/jasmine/final -75000, bank/cloud/final +75000";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    private static readonly LineAtBank Left = new("left", -75_000);
    private static readonly LineAtBank Arrived = new("arrived", 75_000);

    /// <summary>The example of ADR 0005, with the real test bank and between two people. A shop would also owe less then (<see cref="Ledger.LedgerExampleTests"/>).</summary>
    [Fact]
    public async Task Money_that_comes_back_after_the_end_is_booked_and_both_people_read_it()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 123_456);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        stage.Clock.Advance(TimeSpan.FromDays(3));
        await stage.SendBackAsync(payment, 300, "AC04");
        var backAt = stage.Clock.GetUtcNow();
        await payer.Browser.UnlockAsync();
        await recipient.Browser.UnlockAsync();
        Assert.Equal(("completed", null, null), await SeesAsync(payer, payment)); // nobody has asked yet

        for (var i = 0; i < 3; i++) // however often the bank says it
        {
            await SayThatItCameBackAsync(stage, payment, payer);
            Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        }

        Assert.Equal(
            [
                "sending: bank/jasmine/pending -123456, bank/cloud/pending +123456",
                "completed: bank/jasmine/pending +123456, bank/cloud/pending -123456, bank/jasmine/final -123456, bank/cloud/final +123456",
                "came-back: bank/jasmine/final +30000, bank/cloud/pending -30000", "left-again: bank/cloud/pending +30000, bank/cloud/final -30000",
            ],
            await stage.LedgerAsync(payment));
        Assert.Equal((await stage.MoneyAsync(payer) - AllMoney, await stage.MoneyAsync(recipient) - AllMoney), (-93_456, 93_456));
        Assert.Equal(("completed", 30_000, "accountNotUsable"), await SeesAsync(payer, payment));
        Assert.Equal(("completed", 30_000, null), await SeesAsync(recipient, payment)); // why could say something about the other one
        Assert.Equal([backAt, backAt], [await BackAtAsync(payer, payment), await BackAtAsync(recipient, payment)]);
        Assert.Equal([$"{payment} out {recipient.Name} 30000 SYP"], await BackAsync(payer));
        Assert.Equal([$"{payment} in {payer.Name} 30000 SYP"], await BackAsync(recipient));
        Assert.Equal(("sending completed", ""), (await stage.StepsAsync(payment), await stage.ReportsAsync(payment))); // nobody has to do anything
    }

    /// <summary>Two parts on two days, and then the rest. Each is a piece of news of its own, and the payment has the sum and the last time.</summary>
    [Fact]
    public async Task Several_parts_add_up_until_nothing_is_left()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        await stage.TurnAsync(payment);
        var (sum, parts) = (0, new List<long>());

        foreach (var (lira, reason, why) in ((int, string, string)[])[(300, "AC04", "accountNotUsable"), (100, "CUST", "other"), (350, "AC06", "accountNotUsable")])
        {
            stage.Clock.Advance(TimeSpan.FromDays(1));
            await stage.SendBackAsync(payment, lira, reason);
            var backAt = stage.Clock.GetUtcNow();
            await SayThatItCameBackAsync(stage, payment, payer);
            await stage.TurnAsync(payment, Minute);

            sum += lira * 100;
            parts.Insert(0, lira * 100);
            await payer.Browser.UnlockAsync();
            await recipient.Browser.UnlockAsync();
            Assert.Equal(("completed", sum, why), await SeesAsync(payer, payment)); // the last reason
            Assert.Equal(("completed", sum, null), await SeesAsync(recipient, payment));
            Assert.Equal([backAt, backAt], [await BackAtAsync(payer, payment), await BackAtAsync(recipient, payment)]);
            Assert.Equal(parts.Select(part => $"{payment} out {recipient.Name} {part} SYP"), await BackAsync(payer));
            Assert.Equal(parts.Select(part => $"{payment} in {payer.Name} {part} SYP"), await BackAsync(recipient));
        }

        Assert.Equal((AllMoney, AllMoney, ""), (await stage.MoneyAsync(payer), await stage.MoneyAsync(recipient), await SumsAsync(stage, payment)));
        Assert.Equal("", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// The two banks don't say it at the same moment. The payer reads that money is back as soon as their own bank says so, and the recipient that it has
    /// left once theirs does. Until both have, Payzo asks every hour.
    /// </summary>
    [Fact]
    public async Task Each_half_waits_for_the_word_of_its_own_bank()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);

        Answer(banks, [Left, new("back", 30_000)], [Arrived]);
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.TurnAsync(payment, Minute);

        Assert.Equal([Out, Completed, "came-back: bank/jasmine/final +30000, bank/cloud/pending -30000"], await stage.LedgerAsync(payment));
        Assert.Equal((("completed", 30_000, "other"), ("completed", null, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal((1, 0), ((await BackAsync(payer)).Length, (await BackAsync(recipient)).Length));

        var asked = 0;
        Answer(banks, [Left, new("back", 30_000)], [Arrived], () => asked++);
        await stage.AskedForAsync(payment, 3 * Hour);
        Assert.Equal(2 * 2, asked);
        Answer(banks, [Left, new("back", 30_000)], [Arrived, new("away", -30_000)], () => asked++);
        await stage.AskedForAsync(payment, 10 * Hour);

        Assert.Equal(2 * 3, asked); // once more, and then it is over
        Assert.Equal("left-again: bank/cloud/pending +30000, bank/cloud/final -30000", (await stage.LedgerAsync(payment))[3..].Single());
        await payer.Browser.UnlockAsync();
        await recipient.Browser.UnlockAsync();
        Assert.Equal((("completed", 30_000, "other"), ("completed", 30_000, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal((1, 1, ""), ((await BackAsync(payer)).Length, (await BackAsync(recipient)).Length, await stage.ReportsAsync(payment)));
    }

    /// <summary>The other way round. As long as the payer's bank doesn't have the money, nobody knows where it is, so nothing is booked and nobody reads anything.</summary>
    [Fact]
    public async Task If_the_recipients_bank_is_first_its_line_waits_for_the_payers_bank()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);

        Answer(banks, [Left], [Arrived, new("away", -30_000)]);
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.TurnAsync(payment, Minute);

        Assert.Equal([Out, Completed], await stage.LedgerAsync(payment));
        Assert.Equal((("completed", null, null), ("completed", null, null), ""), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment), await stage.ReportsAsync(payment)));

        // In two parts there, and in one here. They are the same money all the same. The bank names the later one first.
        var backAt = stage.Clock.GetUtcNow();
        Answer(banks, [Left, new("back", 50_000)], [Arrived, new("away", -30_000, backAt), new("too", -20_000, backAt - Minute)]);
        await stage.TurnAsync(payment, Hour);

        Assert.Equal(
            [
                Out, Completed, "came-back: bank/jasmine/final +50000, bank/cloud/pending -50000", "left-again: bank/cloud/pending +30000, bank/cloud/final -30000",
                "left-again: bank/cloud/pending +20000, bank/cloud/final -20000",
            ],
            await stage.LedgerAsync(payment));
        await payer.Browser.UnlockAsync();
        await recipient.Browser.UnlockAsync();
        Assert.Equal((("completed", 50_000, "other"), ("completed", 50_000, null), ""), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment), await stage.ReportsAsync(payment)));
        Assert.Equal([stage.Clock.GetUtcNow(), backAt], [await BackAtAsync(payer, payment), await BackAtAsync(recipient, payment)]); // the payer's bank says no time, so it is now
        Assert.Equal("", await stage.ReadAsync(payment, "told_at"));
    }

    /// <summary>
    /// One bank says that money moved, and the other one never does. After a week people have to look. What is booked stays, and whoever's bank said it goes
    /// on reading it. If the other bank says it after all, however late, the rest is booked.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task If_one_bank_never_shows_its_half_people_hear_of_it_after_a_week(bool isPayersBankAlone)
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks, settings: ("Banks:Gateways:0:Times:AskAfterADayEvery", "12:00:00"));
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        LineAtBank[] here = [Left, new("back", 30_000)], there = [Arrived, new("away", -30_000)];

        Answer(banks, isPayersBankAlone ? here : [Left], isPayersBankAlone ? [Arrived] : there);
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(6.9));
        var half = await stage.LedgerAsync(payment);
        Assert.Equal((isPayersBankAlone ? 3 : 2, ""), (half.Length, await stage.ReportsAsync(payment)));

        await stage.AskedForAsync(payment, TimeSpan.FromDays(3));
        Assert.Equal("CameBackAfterTheEnd", await stage.ReportsAsync(payment));
        Assert.Equal("", await stage.ReadAsync(payment, "told_at")); // nobody asks any more
        Assert.Equal(half, await stage.LedgerAsync(payment));

        Answer(banks, here, there);
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.TurnAsync(payment, Minute);
        Assert.Equal(4, (await stage.LedgerAsync(payment)).Length);
        Assert.Equal("bank/cloud/final 45000, bank/jasmine/final -45000", await SumsAsync(stage, payment));
    }

    /// <summary>
    /// The week begins when the half goes missing. A bank that says something else every few days doesn't begin it anew, or it could keep people from ever hearing
    /// of it, and Payzo asking for ever.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bank_that_keeps_talking_does_not_put_off_that_people_hear_of_it(bool isPayersBankAlone)
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks, settings: ("Banks:Gateways:0:Times:AskAfterADayEvery", "12:00:00"));
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        Answer(banks, isPayersBankAlone ? [Left, new("back", 30_000)] : [Left], isPayersBankAlone ? [Arrived] : [Arrived, new("away", -30_000)]);

        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(5));
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(1.9));
        Assert.Equal("", await stage.ReportsAsync(payment));
        await stage.AskedForAsync(payment, TimeSpan.FromDays(1));

        Assert.Equal(("CameBackAfterTheEnd", ""), (await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));

        await SaySomethingAsync(stage, payment, payer, recipient);
        Assert.Equal(2, await AskedAsync()); // each once, and not for another week
        Assert.Equal("", await stage.ReadAsync(payment, "told_at"));

        async Task<int> AskedAsync()
        {
            var (asked, answer) = (0, banks.Asks!);
            banks.Asks = (order, side) =>
            {
                asked++;
                return answer(order, side);
            };
            await stage.AskedForAsync(payment, TimeSpan.FromDays(2));
            return asked;
        }
    }

    /// <summary>
    /// The other way round, the week isn't shorter either. The banks were silent for six days after one of them had spoken, and only then Payzo learned that money
    /// is back. The other bank has a week for its half from that moment.
    /// </summary>
    [Fact]
    public async Task A_half_that_Payzo_learns_of_late_has_a_week_too()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks, settings: ("Banks:Gateways:0:Times:AskAfterADayEvery", "12:00:00"));
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        banks.Asks = (_, _) => Task.FromResult(new BankReply(Answer: null));
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(6));

        Answer(banks, [Left, new("back", 30_000)], [Arrived]);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(6));
        Assert.Equal((3, ""), ((await stage.LedgerAsync(payment)).Length, await stage.ReportsAsync(payment)));

        Answer(banks, [Left, new("back", 30_000)], [Arrived, new("away", -30_000)]);
        await stage.AskedForAsync(payment, TimeSpan.FromDays(1));
        Assert.Equal((4, "", ""), ((await stage.LedgerAsync(payment)).Length, await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));
    }

    /// <summary>
    /// A bank can cut the money into as many parts as it likes, down to a hundredth of a lira. All of them are booked and count in the sum. But a person hears
    /// of ten, and then people look at it: nobody's phone and mailbox belong to a bank.
    /// </summary>
    [Fact]
    public async Task Nobody_hears_of_more_than_ten_parts_of_one_payment()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);

        await ShowAsync(10);
        Assert.Equal(("10 10", "20", ""), (await ToldAsync(), await EventsAsync(), await stage.ReportsAsync(payment)));
        await ShowAsync(12);
        await ShowAsync(13);

        Assert.Equal(("10 10", "20", "CameBackAfterTheEnd"), (await ToldAsync(), await EventsAsync(), await stage.ReportsAsync(payment)));
        Assert.Equal(2 + (2 * 13), (await stage.LedgerAsync(payment)).Length);
        Assert.Equal("bank/cloud/final 73700, bank/jasmine/final -73700", await SumsAsync(stage, payment));
        Assert.Equal((("completed", 1_300, "other"), ("completed", 1_300, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));

        async Task ShowAsync(int parts)
        {
            var numbers = Enumerable.Range(1, parts).ToList();
            Answer(banks, [Left, .. numbers.Select(i => new LineAtBank($"back-{i}", 100))], [Arrived, .. numbers.Select(i => new LineAtBank($"away-{i}", -100))]);
            await SaySomethingAsync(stage, payment, payer, recipient);
            await stage.TurnAsync(payment, Minute);
        }

        Task<string> ToldAsync() => stage.AskAsync(
            $"select string_agg(parts::text, ' ') from (select count(*) as parts from payments.money_back where payment_id = '{payment}' group by customer_id) told");

        Task<string> EventsAsync() => stage.AskAsync($"""select count(*) from events.published where "Name" like '%payments.money-back' and "Content" like '%{payment}%'""");
    }

    /// <summary>
    /// The same if the money went to an account that belongs to nobody on Payzo. Then only the payer hears of it, in one part here, and still people look at a bank
    /// that has cut its half into so many.
    /// </summary>
    [Fact]
    public async Task Too_many_parts_are_a_case_also_if_nobody_on_Payzo_had_the_money()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, account) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        Answer(banks, [Left], [Arrived]);
        var payment = await payer.PayAsync(account, 75_000);
        await stage.TypeAccountAsync(payment);
        Assert.Equal("completed", await stage.TurnAsync(payment));

        await ShowAsync(10);
        Assert.Equal("", await stage.ReportsAsync(payment));
        await ShowAsync(11);

        Assert.Equal("CameBackAfterTheEnd", await stage.ReportsAsync(payment));
        Assert.Equal("bank/cloud/final 73900, bank/jasmine/final -73900", await SumsAsync(stage, payment));

        async Task ShowAsync(int parts)
        {
            LineAtBank[] here = [new("back-10", 1_000), .. parts > 10 ? [new LineAtBank("back-11", 100)] : (LineAtBank[])[]];
            Answer(banks, [Left, .. here], [Arrived, .. Enumerable.Range(1, parts).Select(i => new LineAtBank($"away-{i}", -100))]);
            await SaySomethingAsync(stage, payment, payer, account);
            await stage.TurnAsync(payment, Minute);
        }
    }

    /// <summary>
    /// The payer's bank books the payment a second time by mistake, and puts that right later. Then its answer has only the correction left, which looks like money
    /// that came back. But the payer has lost only what they wanted to pay, and the recipient has it.
    /// </summary>
    [Fact]
    public async Task A_correction_is_no_money_that_came_back_also_if_the_bank_has_forgotten_the_rest()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        LineAtBank again = new("again", -75_000), corrected = new("corrected", 75_000);

        foreach (var shown in (LineAtBank[][])[[Left, again], [again, corrected], [corrected]])
        {
            Answer(banks, shown, [Arrived]);
            await SaySomethingAsync(stage, payment, payer, recipient);
            await stage.TurnAsync(payment, Minute);
        }

        Assert.Equal([Out, Completed], await stage.LedgerAsync(payment));
        Assert.Equal((("completed", null, null), "Contradiction"), (await SeesAsync(payer, payment), await stage.ReportsAsync(payment)));
    }

    /// <summary>
    /// What a bank shows can be more than there is, or not what it showed before. What fits is booked, and the rest is for people, at once. Nobody reads an
    /// amount that isn't in the books.
    /// </summary>
    [Fact]
    public async Task What_does_not_fit_is_not_booked_and_people_look_at_it()
    {
        // What the two banks show first and then, and what is booked, what the payer and the recipient read, and what is reported.
        (string What, LineAtBank[] Here, LineAtBank[] There, LineAtBank[] HereLater, LineAtBank[] ThereLater, string Seen)[] cases =
        [
            ("more is back than there was", [Left], [Arrived], [Left, new("a", 50_000), new("b", 30_000)], [Arrived], "came-back 50000 | 50000 - | CameBackAfterTheEnd"),
            ("one hundredth too much", [Left], [Arrived], [Left, new("a", 75_001)], [Arrived], " | - - | CameBackAfterTheEnd"),
            ("more has left the other account than was there", [Left], [Arrived], [Left], [Arrived, new("c", -75_001)], " | - - | CameBackAfterTheEnd"),
            ("a part has another amount now", [Left, new("a", 10_000)], [Arrived, new("c", -10_000)], [Left, new("a", 20_000)], [Arrived, new("c", -10_000)],
                "came-back 10000, left-again 10000 | 10000 10000 | Contradiction"),
            ("money has left twice, and one of them is back", [Left], [Arrived], [Left, new("again", -75_000), new("a", 75_000)], [Arrived], " | - - | Contradiction"),
            ("each bank shows a line twice", [Left], [Arrived], [Left, new("a", 10_000), new("a", 10_000)], [Arrived, new("c", -10_000), new("c", -10_000)],
                "came-back 10000, left-again 10000 | 10000 10000 | "),
            ("both banks have the same name for their half", [Left], [Arrived], [Left, new("same", 10_000)], [Arrived, new("same", -10_000)], "came-back 10000, left-again 10000 | 10000 10000 | "),
        ];
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));

        var seen = new List<(string, string)>();
        foreach (var (what, here, there, hereLater, thereLater, _) in cases)
        {
            Answer(banks, here, there);
            await payer.Browser.UnlockAsync();
            await recipient.Browser.UnlockAsync();
            var payment = await payer.PayAsync(recipient, 75_000);
            await stage.TurnAsync(payment);
            await stage.AskedForAsync(payment, 2 * Minute); // so that a part that was there from the start has both halves
            Answer(banks, hereLater, thereLater);
            for (var i = 0; i < 2; i++)
            {
                await SaySomethingAsync(stage, payment, payer, recipient);
                await stage.TurnAsync(payment, Minute);
            }

            var booked = await stage.AskAsync(
                $"select string_agg(step || ' ' || amount, ', ' order by number) from ledger.entries where payment_id = '{payment}' and step not in ('sending', 'completed')");
            var (mine, theirs) = ((await SeesAsync(payer, payment)).AmountBack, (await SeesAsync(recipient, payment)).AmountBack);
            seen.Add((what, $"{booked} | {mine?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} {theirs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} | {await stage.ReportsAsync(payment)}"));
        }

        Assert.Equal(cases.Select(one => (one.What, one.Seen)), seen);
    }

    /// <summary>
    /// Both people have their account at the same bank, which books two lines: out of the one and into the other. Each has a name of its own. Payzo asks
    /// it twice, once about each account.
    /// </summary>
    [Fact]
    public async Task Within_one_bank_both_halves_are_booked_there()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 75_000);
        await stage.TurnAsync(payment);
        await stage.SendBackAsync(payment, 750);
        await SayThatItCameBackAsync(stage, payment, payer);
        await stage.TurnAsync(payment, Minute);

        Assert.Equal(
            ["came-back: bank/jasmine/final +75000, bank/jasmine/pending -75000", "left-again: bank/jasmine/pending +75000, bank/jasmine/final -75000"],
            (await stage.LedgerAsync(payment))[2..]);
        Assert.Equal((("completed", 75_000, "accountNotUsable"), ("completed", 75_000, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal("", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// A bank that uses one reference for both lines doesn't keep to rule 7 of ADR 0004, and the ledger can't tell whether it has booked the second one. So
    /// that one isn't booked, and people hear of it (#59 asks each bank for that rule).
    /// </summary>
    [Fact]
    public async Task If_one_bank_has_one_name_for_both_halves_the_second_is_not_booked_and_people_look_at_it()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        Answer(banks, [Left], [Arrived]);
        var payment = await payer.PayAsync(recipient, 75_000);
        await stage.TurnAsync(payment);
        Answer(banks, [Left, new("same", 30_000)], [Arrived, new("same", -30_000)]);
        await SaySomethingAsync(stage, payment, payer, recipient, to: "jasmine");
        await stage.TurnAsync(payment, Minute);

        Assert.Equal(["came-back: bank/jasmine/final +30000, bank/jasmine/pending -30000"], (await stage.LedgerAsync(payment))[2..]);
        Assert.Equal((("completed", 30_000, "other"), ("completed", null, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal("CameBackAfterTheEnd", await stage.ReportsAsync(payment));
    }

    /// <summary>
    /// The recipient's bank can't say what happens in its accounts. That the money had arrived, both people read on the word of the payer's bank, and so
    /// they do now: both halves are booked at once.
    /// </summary>
    [Fact]
    public async Task If_the_recipients_bank_cannot_speak_both_halves_are_booked_at_once_and_both_people_read_it()
    {
        await using var stage = Stage.Build(server, controls: true, settings: ("Banks:Gateways:0:Banks:1:Abilities:1", "FindName"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        await stage.SendBackAsync(payment, 300);
        await SayThatItCameBackAsync(stage, payment, payer);

        Assert.Equal(0, await stage.AskedForAsync(payment, Hour, "cloud"));

        Assert.Equal([Out, Completed, "came-back-whole: bank/jasmine/final +30000, bank/cloud/final -30000"], await stage.LedgerAsync(payment));
        await payer.Browser.UnlockAsync();
        await recipient.Browser.UnlockAsync();
        Assert.Equal((("completed", 30_000, "accountNotUsable"), ("completed", 30_000, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal([$"{payment} out {recipient.Name} 30000 SYP"], await BackAsync(payer));
        Assert.Equal([$"{payment} in {payer.Name} 30000 SYP"], await BackAsync(recipient));
        Assert.Equal(("", ""), (await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));
    }

    /// <summary>
    /// A part of the money is back already when Payzo first hears that it had arrived. The payment ends, and what came back is booked with it. The payer's
    /// bank knows that it arrived, so nobody has asked the other one. That comes a minute later, also if no bank ever says anything by itself.
    /// </summary>
    [Fact]
    public async Task What_is_back_already_when_the_payment_ends_is_booked_with_its_ending()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payment = await payer.PayAsync(recipient, 75_000);
        Answer(banks, [Left, new("back", 30_000)], [Arrived, new("away", -30_000)]);

        Assert.Equal("completed", await stage.TurnAsync(payment));
        Assert.Equal([Out, Completed, "came-back: bank/jasmine/final +30000, bank/cloud/pending -30000"], await stage.LedgerAsync(payment));
        Assert.Equal((("completed", 30_000, "other"), ("completed", null, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));

        await stage.AskedForAsync(payment, 2 * Minute);
        Assert.Equal("left-again: bank/cloud/pending +30000, bank/cloud/final -30000", (await stage.LedgerAsync(payment))[3..].Single());
        Assert.Equal(("completed", 30_000, null), await SeesAsync(recipient, payment));
        Assert.Equal(("", ""), (await stage.ReportsAsync(payment), await stage.ReadAsync(payment, "told_at")));
    }

    /// <summary>
    /// The first copy of the server waits so long for the other bank that a second one takes the payment too. Both get the same answer at the same
    /// moment. The books, what people see and the events have each half once.
    /// </summary>
    [Fact]
    public async Task Two_copies_that_hear_the_same_at_the_same_moment_book_it_once()
    {
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks);
        await using var second = stage.StartAgain(banks);
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        var (waiting, both) = (0, new TaskCompletionSource());
        Answer(banks, [Left, new("back", 30_000)], [Arrived, new("away", -30_000)]);
        var answer = banks.Asks!;
        banks.Asks = async (order, side) =>
        {
            if (side == PaymentSide.Payer)
            {
                return await answer(order, side);
            }

            if (Interlocked.Increment(ref waiting) == 2)
            {
                both.SetResult();
            }

            await both.Task.WaitAsync(30 * Second, TestContext.Current.CancellationToken);
            return await answer(order, side);
        };
        await SaySomethingAsync(stage, payment, payer, recipient);

        var first = stage.TurnAsync(payment, Minute);
        for (var i = 0; Volatile.Read(ref waiting) == 0; i++)
        {
            Assert.True(i < 400, "The first copy never asked the other bank.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        await Task.WhenAll(first, second.TurnAsync(payment, 46 * Second));

        Assert.Equal((2, 4), (waiting, (await stage.LedgerAsync(payment)).Length));
        Assert.Equal((("completed", 30_000, "other"), ("completed", 30_000, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal((1, 1), ((await BackAsync(payer)).Length, (await BackAsync(recipient)).Length));
        Assert.Equal("2", await stage.AskAsync($"""select count(*) from events.published where "Name" like '%payments.money-back' and "Content" like '%{payment}%'"""));
    }

    /// <summary>
    /// The entry in the books, what the person sees and the event are saved together, or not at all. An entry alone would count as done for good, and nobody would
    /// ever hear of the money.
    /// </summary>
    [Theory]
    [InlineData("ledger.lines")]
    [InlineData("admin.audit_records")]
    [InlineData("payments.money_back")]
    [InlineData("events.published")] // saved last
    public async Task A_half_is_saved_whole_or_not_at_all(string broken)
    {
        var name = $"payzo_back_broken_{broken.Replace('.', '_')}";
        var banks = new BanksInBetween { Sends = _ => Task.FromResult(SendOutcome.Taken) };
        await using var stage = Stage.Build(server, banks: banks, database: await server.NewDatabaseAsync(name));
        var (payer, recipient, payment) = await CompletedAsync(stage, banks);
        Answer(banks, [Left, new("back", 30_000)], [Arrived, new("away", -30_000)]);
        await SaySomethingAsync(stage, payment, payer, recipient);
        await stage.AskAsync($"revoke insert on {broken} from payzo_app");

        var error = await Record.ExceptionAsync(() => stage.TurnAsync(payment, Minute));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (error as PostgresException ?? error?.InnerException as PostgresException)?.SqlState);
        Assert.Equal([Out, Completed], await stage.LedgerAsync(payment));
        Assert.Equal((("completed", null, null), ("completed", null, null)), (await SeesAsync(payer, payment), await SeesAsync(recipient, payment)));
        Assert.Equal("0 0 0", await SavedAsync());

        // Nothing is lost by that: the next turn does it all. It comes an hour later, because nobody is waiting for it.
        await stage.AskAsync($"grant insert on {broken} to payzo_app");
        await stage.TurnAsync(payment, Hour);
        Assert.Equal(4, (await stage.LedgerAsync(payment)).Length);
        Assert.Equal("2 2 2", await SavedAsync());

        // The lines of the banks, what people see and the events.
        Task<string> SavedAsync() => stage.AskAsync(
            $"""
            select concat_ws(' ', (select count(*) from payments.lines where payment_id = '{payment}' and reference ~ '^(back|away)'),
              (select count(*) from payments.money_back where payment_id = '{payment}'),
              (select count(*) from events.published where "Name" like '%payments.money-back' and "Content" like '%{payment}%'))
            """);
    }

    /// <summary>
    /// Money came back while the release before this one ran. That one noted the line and told people, and booked nothing. Its update wakes such a payment, and
    /// Payzo asks the banks once more. It does that as the owner of the tables, whom the database shows no rows of customers.
    /// </summary>
    [Fact]
    public async Task What_the_release_before_only_reported_is_booked_after_the_update()
    {
        const string name = "payzo_back_before_update";
        await using var stage = Stage.Build(server, controls: true, database: await server.NewDatabaseAsync(name));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var (reported, other) = (await payer.PayAsync(recipient, 75_000), await payer.PayAsync(recipient, 100));
        await stage.TurnAsync(reported);
        await stage.TurnAsync(other);
        await stage.SendBackAsync(reported, 300);
        var line = await stage.CameBackAsync(server, reported, payer);
        await stage.AskAsync(
            $"""
            insert into payments.lines (payment_id, side, reference, amount, customer_id, seen_at)
            select id, 'Payer', '{line.Line}', 30000, customer_id, now() from payments.payments where id = '{reported}';
            insert into payments.reports (payment_id, reason, customer_id, at) select id, 'CameBackAfterTheEnd', customer_id, now() from payments.payments where id = '{reported}';
            """);

        await using var owner = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await owner.OpenAsync(Cancelled);
        // Somebody is paying at this very moment. Nobody waits for the update longer than it has to wait for them.
        await using (var paying = new NpgsqlConnection(server.ConnectionOfOwner(name)))
        {
            await paying.OpenAsync(Cancelled);
            await using var transaction = await paying.BeginTransactionAsync(Cancelled);
            await RunAsync(paying, "lock table payments.payments in row exclusive mode");
            var watch = Stopwatch.StartNew();
            await RunAsync(owner, _20261228221915_AddMoneyBack.WakeThoseWithMoneyBack);
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, 5 * Second); // it gives up after half a second
            Assert.Equal((" ", "True"), (await WokenAsync(), await IsProtectedAsync()));
        }

        await RunAsync(owner, _20261228221915_AddMoneyBack.WakeThoseWithMoneyBack);
        var woken = await WokenAsync();
        Assert.Equal(("True", "True"), (await stage.AskAsync($"select next_at = told_at + interval '15 minutes' from payments.payments where id = '{reported}'"), await IsProtectedAsync()));
        await RunAsync(owner, _20261228221915_AddMoneyBack.WakeThoseWithMoneyBack);
        Assert.Equal(woken, await WokenAsync()); // it changes nothing any more
        Assert.Equal("", await stage.ReadAsync(other, "told_at"));

        await stage.TurnAsync(reported, 16 * Minute);
        Assert.Equal(["came-back", "left-again"], (await stage.LedgerAsync(reported))[2..].Select(entry => entry.Split(':')[0]));
        await payer.Browser.UnlockAsync();
        Assert.Equal(("completed", 30_000, "accountNotUsable"), await SeesAsync(payer, reported));

        Task<string> WokenAsync() => stage.AskAsync($"select coalesce(told_at::text, '') || ' ' || case when told_at is null then '' else next_at::text end from payments.payments where id = '{reported}'");

        Task<string> IsProtectedAsync() => stage.AskAsync("select bool_and(relforcerowsecurity) from pg_class where oid in ('payments.payments'::regclass, 'payments.reports'::regclass)");

        static async Task RunAsync(NpgsqlConnection connection, string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(Cancelled);
        }
    }

    private static async Task<(Person Payer, Person Recipient, Guid Payment)> CompletedAsync(Stage stage, BanksInBetween banks)
    {
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        Answer(banks, [Left], [Arrived]);
        var payment = await payer.PayAsync(recipient, 75_000);
        Assert.Equal("completed", await stage.TurnAsync(payment));
        return (payer, recipient, payment);
    }

    /// <summary>What the two banks show from now on. No bank gives two payments a line with the same name, so each has that of its payment in it.</summary>
    private static void Answer(BanksInBetween banks, LineAtBank[] here, LineAtBank[] there, Action? isAsked = null) => banks.Asks = (order, side) =>
    {
        isAsked?.Invoke();
        var lines = (side == PaymentSide.Payer ? here : there).Select(line => line with { Reference = $"{line.Reference}-{order.Id}" });
        return Task.FromResult<BankReply>(new(new PaymentAtBank(IsKnown: true, side == PaymentSide.Payer ? BankSays.Arrived : BankSays.NotDone, WhyRefused.Other, Code: null, [.. lines])));
    };

    /// <summary>Something true that isn't about money. It only makes Payzo ask.</summary>
    private async Task SaySomethingAsync(Stage stage, Guid payment, Person payer, Person recipient, string to = "cloud") => Assert.Equal(
        HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.Status, await stage.StatusOfAsync(payment, payer, recipient, "ACCC", to: to)))).Status);

    private async Task SayThatItCameBackAsync(Stage stage, Guid payment, Person payer) => Assert.Equal(
        HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))))).Status);

    /// <summary>What somebody reads on the page of a payment.</summary>
    private static async Task<(string? State, long? AmountBack, string? Reason)> SeesAsync(Person person, Guid payment)
    {
        var read = await person.Browser.GetAsync($"/payments/{payment}");
        Assert.Equal(HttpStatusCode.OK, read.Status);
        var back = read.Body.GetProperty("amountBack");
        return (read.Body.GetProperty("state").GetString(), back.ValueKind == JsonValueKind.Null ? null : back.GetInt64(), read.Body.GetProperty("reason").GetString());
    }

    private static async Task<DateTimeOffset> BackAtAsync(Person person, Guid payment) =>
        (await person.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("backAt").GetDateTimeOffset();

    /// <summary>What an open app hears of money that went back after the end, such as "019b… out Lama Haddad 30000 SYP", the newest first.</summary>
    private static async Task<string[]> BackAsync(Person person)
    {
        var answer = await person.Browser.GetAsync("/arrivals");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return
        [
            .. from one in answer.Body.GetProperty("back").EnumerateArray()
               select string.Join(' ', ((string[])["payment", "direction", "person", "amount", "currency"]).Select(name => $"{one.GetProperty(name)}")),
        ];
    }

    /// <summary>What stands in the ledger's accounts because of this payment. Empty if all of it adds up to nothing.</summary>
    private static Task<string> SumsAsync(Stage stage, Guid payment) => stage.AskAsync(
        $"""
        select string_agg(account || ' ' || total, ', ' order by account) from (
          select account, sum(l.amount) as total from ledger.entries e join ledger.lines l on l.entry_id = e.id where e.payment_id = '{payment}' group by account having sum(l.amount) <> 0) sums
        """);
}
