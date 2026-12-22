using FsCheck;
using FsCheck.Fluent;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Payzo, the gateway and a core system that is slow, all of them real and with one clock. This is the whole way of a payment,
/// from "approved" to its ending, with everything that can go wrong in between: the courses of <c>orders.py</c>.
/// </summary>
public sealed class SlowPaymentTests(PayzoServer server)
{
    private const long Amount = 100;

    /// <summary>
    /// Two instructions wait in the bank, and nobody has heard of either. The first one runs out, the
    /// second one is carried out much later. In between, nobody may read "not sent".
    /// </summary>
    [Fact]
    public async Task A_payment_that_waits_in_the_bank_is_checking_until_the_bank_has_decided()
    {
        var core = new SlowCore();
        await using var stage = Stage.Build(server, slow: core);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, Amount);

        // Payzo sends again only as long as it has heard nothing at all from the bank.
        stage.Messenger.Questions = Messenger.Lost;
        await LoseAsync(TimeSpan.Zero);
        await LoseAsync(TimeSpan.FromMinutes(4.5));
        stage.Messenger.Questions = Messenger.Through;
        foreach (var minutes in (double[])[2, 2.5]) // 6.5 and 9 minutes after the approval
        {
            Assert.Equal("checking", await stage.TurnAsync(payment, TimeSpan.FromMinutes(minutes)));
        }

        await core.WorkAsync(stage.Bank, core.Queue[1]);
        Assert.Equal("completed", await stage.TurnAsync(payment, TimeSpan.FromMinutes(1)));
        Assert.Equal(25_000_000 - Amount, await server.MoneyAsync(payer));

        async Task LoseAsync(TimeSpan after)
        {
            stage.Clock.Advance(after);
            var turn = stage.CarryAsync(payment);
            (await core.ArrivesAsync()).TimeOut();
            await turn;
        }
    }

    [Fact]
    public async Task Whatever_goes_wrong_Payzo_says_what_is_true_and_the_money_moves_once_or_not_at_all()
    {
        var core = new SlowCore();
        await using var stage = Stage.Build(server, slow: core);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());

        await Randomly.CheckAsync(
            Courses,
            smaller: course => Randomly.WithoutOne(course.Steps).Select(steps => new Course(steps)),
            holds: course => IsTrueAsync(course, stage, core, payer, recipient),
            count: 40);
    }

    /// <param name="After">How much time passes first.</param>
    /// <param name="Fate">What happens to the instruction, if Payzo sends one.</param>
    /// <param name="IsAnswerLost">Whether Payzo hears nothing when it asks how the payment stands.</param>
    /// <param name="Work">Which of the waiting orders the core system carries out after that, if any.</param>
    private sealed record Step(TimeSpan After, Fate Fate, bool IsAnswerLost, Work Work);

    private enum Fate
    {
        CarriedOutAtOnce,

        /// <summary>The gateway gives up on the core system, and the order goes on waiting there.</summary>
        LeftWaiting,

        /// <summary>It never gets to the gateway.</summary>
        Lost,

        /// <summary>It is carried out, and Payzo never hears of it.</summary>
        AnswerLost,
    }

    private enum Work
    {
        None,
        Oldest,
        Newest,
    }

    private sealed record Course(IReadOnlyList<Step> Steps)
    {
        public override string ToString() => string.Join(", ", Steps.Select(step => $"+{step.After.TotalSeconds} s {step.Fate}{(step.IsAnswerLost ? " and no answer" : "")}{(step.Work == Work.None ? "" : $", then the {step.Work} is carried out")}"));
    }

    private static readonly Gen<Course> Courses =
        from steps in Gen.NonEmptyListOf(
            from after in Gen.Elements(0, 2, 10, 60, 150, 270, 600)
            from fate in Gen.Frequency((1, Gen.Constant(Fate.CarriedOutAtOnce)), (5, Gen.Constant(Fate.LeftWaiting)), (3, Gen.Constant(Fate.Lost)), (1, Gen.Constant(Fate.AnswerLost)))
            from isLost in Gen.Elements(true, false)
            from work in Gen.Frequency((5, Gen.Constant(Work.None)), (1, Gen.Constant(Work.Oldest)), (1, Gen.Constant(Work.Newest)))
            select new Step(TimeSpan.FromSeconds(after), fate, isLost, work))
        select new Course([.. steps.Take(8)]);

    private async Task IsTrueAsync(Course course, Stage stage, SlowCore core, Person payer, Person recipient)
    {
        await payer.Browser.UnlockAsync(); // time has passed for this phone too
        var payment = await payer.PayAsync(recipient, Amount);
        foreach (var step in course.Steps)
        {
            stage.Clock.Advance(step.After);
            stage.Messenger.Orders = step.Fate switch
            {
                Fate.Lost => Messenger.Lost,
                Fate.AnswerLost => Messenger.AnswerLost,
                _ => Messenger.Through,
            };
            stage.Messenger.Questions = step.IsAnswerLost ? Messenger.Lost : Messenger.Through;
            await TurnAsync(step.Fate);
            if (step.Work != Work.None && core.Queue is [var oldest, ..] and [.., var newest])
            {
                await core.WorkAsync(stage.Bank, step.Work == Work.Oldest ? oldest : newest);
            }

            await SeesTheTruthAsync();
        }

        // The bank gets to all of it, and answers again. Then there is an ending, and it is the right one.
        while (core.Queue is [var waiting, ..])
        {
            await core.WorkAsync(stage.Bank, waiting);
        }

        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Through, Messenger.Through);
        stage.Clock.Advance(TimeSpan.FromMinutes(16));
        await TurnAsync(Fate.CarriedOutAtOnce);
        await SeesTheTruthAsync();
        Assert.Equal(await IsBookedAsync() ? "completed" : "refused", await stage.StateAsync(payment));

        async Task TurnAsync(Fate fate)
        {
            using var over = new CancellationTokenSource();
            var turn = stage.CarryAsync(payment);
            var arrives = core.ArrivesAsync(over.Token);
            if (await Task.WhenAny(turn, arrives) == arrives)
            {
                var order = await arrives;
                if (fate == Fate.LeftWaiting)
                {
                    order.TimeOut();
                }
                else
                {
                    await core.WorkAsync(stage.Bank, order);
                }
            }
            else
            {
                await over.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => arrives);
            }

            await turn;
        }

        async Task SeesTheTruthAsync()
        {
            var (state, isBooked) = (await stage.StateAsync(payment), await IsBookedAsync());
            Assert.True(state != "completed" || isBooked, "Payzo says \"sent\", and nothing has moved.");
            var canStillMove = core.Queue.Any(order => order.Order.NotAfter > stage.Clock.GetUtcNow());
            Assert.True(state != "refused" || (!isBooked && !canStillMove), "Payzo says \"not sent\", and the money has moved or still can.");
            Assert.True(state is "sending" or "checking" or "completed" or "refused", $"Between these two banks, a payment is never {state}.");
        }

        async Task<bool> IsBookedAsync() => await server.AskAsync($"select count(*) from core.bookings where reference = '{payment:N}'", "test_bank_core") == "1";
    }
}
