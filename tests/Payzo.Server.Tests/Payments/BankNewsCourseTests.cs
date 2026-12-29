using System.Net;
using System.Text.RegularExpressions;
using FsCheck;
using FsCheck.Fluent;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Messages are hints. So whatever a bank sends, in whatever order, twice or never, a payment has to end as it would have without a single one,
/// and the books have to say the same. Here the same course of a payment runs twice: once in silence, and once with the messages. The bank may be
/// slow and forget, but it doesn't deny a payment that Payzo never heard of: then a message does make a difference (<see cref="BankNewsTests"/>).
/// Money that comes back after the end is another matter: nobody asks about a payment that has ended. So in both courses the bank says that, once.
/// </summary>
public sealed class BankNewsCourseTests(PayzoServer server)
{
    private const long Amount = 100;

    /// <summary>What becomes of the order in the bank, long after everybody has given up on the call.</summary>
    private enum Fate
    {
        Arrives,

        /// <summary>Its turn never comes, so it runs out.</summary>
        NeverStarts,

        /// <summary>The other bank can't add the money, and a minute later it is back.</summary>
        ComesBack,

        /// <summary>It arrives, and minutes later somebody sends a part of it back.</summary>
        ComesBackAfterTheEnd,
    }

    private enum Says
    {
        Arrived,
        CameBack,
        Completed,
        Refused,
        AnotherAmount,
        AnotherPayment,
    }

    /// <param name="At">How long after the approval it comes, in seconds.</param>
    /// <param name="IsTwice">Whether the bank sends it again a little later, with the same number.</param>
    private sealed record Message(int At, Says Says, bool IsTwice);

    /// <param name="StartsAt">When the turn of the order comes in the bank, in seconds.</param>
    /// <param name="HidesUntil">Until then the bank refuses the payment as a repeat (AM05) and shows no line of it.</param>
    /// <param name="Forgets">Whether the bank forgets the payment some minutes after it ended, instead of after 90 days.</param>
    private sealed record Course(Fate Fate, int StartsAt, int HidesUntil, bool Forgets, IReadOnlyList<Message> Messages)
    {
        public override string ToString() =>
            $"{Fate}, starts at {StartsAt} s, hides until {HidesUntil} s{(Forgets ? ", forgets" : "")}: {string.Join(", ", Messages.Select(one => $"{one.Says} at {one.At} s{(one.IsTwice ? " twice" : "")}"))}";
    }

    /// <summary>How long a course is. By then, a payment that never started is called refused.</summary>
    private const int End = 900;

    private static readonly Gen<Course> Courses =
        from fate in Gen.Elements(Enum.GetValues<Fate>())
        from startsAt in Gen.Elements(3, 45, 200, 280)
        from hides in Gen.Elements(0, 0, 120, 340)
        from forgets in Gen.Elements(true, false)
        from messages in Gen.ListOf(
            from at in Gen.Choose(1, End)
            from says in Gen.Elements(Enum.GetValues<Says>())
            from isTwice in Gen.Elements(true, false)
            select new Message(at, says, isTwice))
        select new Course(fate, startsAt, hides, forgets, [.. messages.Take(8)]);

    [Fact]
    public async Task Whatever_a_bank_says_by_itself_the_payment_ends_the_same_as_in_silence()
    {
        var core = new SlowCore();
        var database = await server.NewDatabaseAsync("payzo_news_courses");
        // Fewer questions than usual in the first minute, or this would take a few minutes.
        await using var stage = Stage.Build(server, slow: core, controls: true, database: database, settings: ("Banks:Gateways:0:Times:AskAtFirstEvery", "00:00:15"));
        // The page of the bank knows only the real time. So everybody signs up at a copy of Payzo that does too, and then goes on at this one.
        await using var today = server.Start(settings: database);
        await WakeUpAsync(stage, core, await (await stage.NewPersonAsync()).PayAsync(await stage.NewPersonAsync("cloud"), Amount));

        await Randomly.CheckAsync(
            Courses,
            smaller: course => Randomly.WithoutOne(course.Messages).Select(messages => course with { Messages = messages }),
            holds: async course =>
            {
                // New people each time, and first in silence. So when a course fails, it is because of its messages, and not because an earlier one has left
                // a payment open between the same two.
                var (payer, recipient) = (stage.Here(await server.NewPersonAsync(copy: today.Http)), stage.Here(await server.NewPersonAsync("cloud", today.Http)));
                var silent = await FollowAsync(course with { Messages = [] }, stage, core, payer, recipient);
                Assert.Equal(
                    course.Fate switch
                    {
                        Fate.NeverStarts => ("refused", ""),
                        Fate.ComesBack => ("returned", ""),
                        Fate.ComesBackAfterTheEnd => ("completed", "bank/cloud/final 60, bank/jasmine/final -60"),
                        _ => ("completed", "bank/cloud/final 100, bank/jasmine/final -100"),
                    },
                    silent);
                Assert.Equal(silent, await FollowAsync(course, stage, core, payer, recipient));
            },
            count: 12);
    }

    /// <summary>A bank that has just started can turn the first order away, because it waits only two seconds for Payzo's keys.</summary>
    private static async Task WakeUpAsync(Stage stage, SlowCore core, Guid payment)
    {
        var (arrives, turn) = (core.ArrivesAsync(), stage.CarryAsync(payment));
        while (await Task.WhenAny(arrives, turn) != arrives)
        {
            stage.Clock.Advance(TimeSpan.FromSeconds(2));
            turn = stage.CarryAsync(payment);
        }

        (await arrives).TimeOut();
        await turn;
    }

    /// <returns>How the payment ended, and what is in the books. How many entries that took depends on how often Payzo has asked, and the sums don't.</returns>
    private async Task<(string State, string Ledger)> FollowAsync(Course course, Stage stage, SlowCore core, Person payer, Person recipient)
    {
        // An earlier course can have failed in the middle.
        core.Queue.Clear();
        stage.Messenger.Changes = null;
        await payer.Browser.UnlockAsync(); // time has passed for this phone too
        var payment = await payer.PayAsync(recipient, Amount);
        var approvedAt = stage.Clock.GetUtcNow();
        var turn = stage.CarryAsync(payment);
        var order = await core.ArrivesAsync();
        order.TimeOut();
        await turn; // it also asks, and hears that the bank has the order, so it doesn't send it again

        List<(int At, Func<Task> Happens)> events =
        [
            .. course.Messages.SelectMany(message => Brought(message)),
            (course.HidesUntil, () => Task.FromResult(stage.Messenger.Changes = null)),
        ];
        if (course.HidesUntil > 0)
        {
            stage.Messenger.Changes = Hidden;
        }

        if (course.Fate != Fate.NeverStarts)
        {
            events.Add((course.StartsAt, StartAsync));
        }

        if (course.Fate == Fate.ComesBackAfterTheEnd)
        {
            events.Add((550, () => stage.SendBackAsync(payment, 0.40m)));
            events.Add((551, async () => await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, payment, payer))))));
        }

        if (course.Forgets)
        {
            events.Add((650, async () => await server.AskAsync($"delete from gateway.payment_orders where reference = '{payment:N}'", "test_bank_gateway")));
        }

        foreach (var (at, happens) in events.Where(one => one.At > 0).OrderBy(one => one.At))
        {
            await UntilAsync(at);
            await happens();
        }

        await UntilAsync(End + 120); // so that Payzo has asked about the last message too
        return (await stage.StateAsync(payment), await stage.AskAsync(
            $"""
            select string_agg(account || ' ' || total, ', ' order by account) from (
              select account, sum(l.amount) as total from ledger.entries e join ledger.lines l on l.entry_id = e.id where e.payment_id = '{payment}' group by account having sum(l.amount) <> 0) sums
            """));

        async Task StartAsync()
        {
            if (course.Fate == Fate.ComesBack)
            {
                await server.AskAsync(
                    $"""
                    insert into core.returns (id, withdrawal_id, bank, partner, reference, amount, reason, was_credited, booked_at)
                    values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', '{payment:N}', 1, 'AC04', false, '{stage.Clock.GetUtcNow().AddMinutes(1):O}')
                    """, "test_bank_core");
            }

            await core.WorkAsync(stage.Bank, order);
        }

        Task UntilAsync(int at) => stage.AskedForAsync(payment, approvedAt.AddSeconds(at) - stage.Clock.GetUtcNow());

        IEnumerable<(int, Func<Task>)> Brought(Message message)
        {
            var number = $"{Guid.NewGuid():N}";
            string? text = null;
            yield return (message.At, BringAsync);
            if (message.IsTwice)
            {
                yield return (Math.Min(message.At + 30, End), BringAsync);
            }

            async Task BringAsync()
            {
                var kind = message.Says is Says.Completed or Says.Refused ? BankNews.Status : BankNews.MoneyMoved;
                var arrived = await stage.ArrivedAsync(server, payment, recipient, amount: Amount);
                text ??= message.Says switch
                {
                    Says.Completed => await stage.StatusOfAsync(payment, payer, recipient, "ACCC", amount: "1.00"),
                    Says.Refused => await stage.StatusOfAsync(payment, payer, recipient, "RJCT", amount: "1.00"),
                    Says.CameBack => BankNews.Write(arrived with { Bank = "jasmine", Account = payer.AccountNumber, Line = "back", WhyBack = "AC04" }),
                    Says.AnotherAmount => BankNews.Write(arrived with { Amount = "2.00" }),
                    Says.AnotherPayment => BankNews.Write(arrived with { Uetr = $"{Guid.NewGuid()}" }),
                    _ => BankNews.Write(arrived),
                };
                Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(stage.Sign(server, kind, text, number))).Status);
            }
        }
    }

    /// <summary>The bank speaks of the repeat and not of the payment, and shows nothing that it has booked.</summary>
    private static string Hidden(string said)
    {
        var status = Regex.Replace(
            said, "<TxSts>.*?</TxSts>(<StsRsnInf>.*?</StsRsnInf>)?", "<TxSts>RJCT</TxSts><StsRsnInf><Rsn><Cd>AM05</Cd></Rsn></StsRsnInf>");
        return Regex.Replace(status, "<Ntry>.*</Ntry>", "");
    }
}
