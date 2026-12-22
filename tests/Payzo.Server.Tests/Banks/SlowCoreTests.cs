using System.Net;
using BankGateway.CoreSystem;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.Extensions.Time.Testing;
using TestBank.Core;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The gateway in front of a core system that is slow, or silent. The worst that can happen is that the gateway says
/// "refused", the person pays in another way, and then the money leaves after all.
/// </summary>
public sealed class SlowCoreTests(PayzoServer server) : PaymentsByHand(server), IAsyncLifetime
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly SlowCore _core = new();
    private TestBankServer _bank = null!;
    private HttpClient _client = null!;
    private LinkedPayer _payer = null!;
    private string _recipient = null!;

    public async ValueTask InitializeAsync()
    {
        _bank = Server.Bank.Another(_clock, _core.Replace, Server.Bank.ItsName);
        _client = _bank.NewClient(Ours);
        _payer = await LinkAtServerAsync();
        _recipient = await OpenAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _bank.DisposeAsync();
    }

    /// <summary>
    /// The first message counts until minute 5. A repeat at minute 4 counts until minute 9, and waits in the core system. At
    /// minute 6.5 the first one is over, and the second one isn't.
    /// </summary>
    [Theory]
    [InlineData("the calls take too long")]
    [InlineData("the partner hangs up")]
    public async Task While_an_order_can_still_be_carried_out_nobody_hears_that_it_is_refused(string how)
    {
        var payment = new Payment(_payer.Account, _recipient, "100.00");
        var first = await SendAndLoseAsync();
        _clock.Advance(4 * Minute);
        var second = await SendAndLoseAsync();

        _clock.Advance(2.5 * Minute);
        Assert.Equal(("PDNG", null), await AskedAsync(payment));
        Assert.Equal(BookingOutcome.TooLate, await _core.WorkAsync(_bank, first));
        Assert.Equal(("PDNG", null), await AskedAsync(payment));
        Assert.Equal(BookingOutcome.Booked, await _core.WorkAsync(_bank, second));

        Assert.Equal(("ACCC", null), await AskedAsync(payment));
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(("ACCC", null), await AskedAsync(payment));

        async Task<WaitingOrder> SendAndLoseAsync()
        {
            using var hangUp = new CancellationTokenSource();
            var sending = OrderAsync(_client, _payer.Token, payment, _clock, cancellationToken: hangUp.Token);
            var order = await _core.ArrivesAsync();
            if (how == "the partner hangs up")
            {
                await hangUp.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
                await order.IsLeftAsync();
            }
            else
            {
                order.TimeOut();
                Assert.Equal(HttpStatusCode.InternalServerError, (await sending).Http);
            }

            return order;
        }
    }

    /// <summary>
    /// The core system still has the first order when it says about the second one that there isn't enough money. Then money
    /// arrives, and the first one is carried out.
    /// </summary>
    [Fact]
    public async Task Too_little_money_for_one_order_is_no_refusal_while_another_one_is_waiting()
    {
        await SetMoneyAsync(0);
        var payment = new Payment(_payer.Account, _recipient, "100.00");
        var sending = OrderAsync(_client, _payer.Token, payment, _clock);
        var first = await _core.ArrivesAsync();
        first.TimeOut();
        await sending;
        sending = OrderAsync(_client, _payer.Token, payment, _clock);
        var second = await _core.ArrivesAsync();

        Assert.Equal(BookingOutcome.NotEnoughMoney, await _core.WorkAsync(_bank, second));
        Assert.Equal(("PDNG", null), Said(await sending));

        await SetMoneyAsync(100);
        Assert.Equal(BookingOutcome.Booked, await _core.WorkAsync(_bank, first));
        Assert.Equal(("ACCC", null), await AskedAsync(payment));
    }

    /// <summary>With no other order on its way, the answer is final at once, and the person hears why.</summary>
    [Fact]
    public async Task Too_little_money_is_a_refusal_when_nothing_else_is_waiting()
    {
        await SetMoneyAsync(0);
        var payment = new Payment(_payer.Account, _recipient, "100.00");
        var sending = OrderAsync(_client, _payer.Token, payment, _clock);
        await _core.WorkAsync(_bank, await _core.ArrivesAsync());

        Assert.Equal(("RJCT", "AM04"), Said(await sending));
        await SetMoneyAsync(100);
        Assert.Equal(("RJCT", "AM04"), Said(await OrderAsync(_client, _payer.Token, payment, _clock))); // it isn't even sent on
        Assert.Equal(("RJCT", "AM04"), await AskedAsync(payment));
    }

    /// <summary>
    /// A core system that keeps no time limit breaks a rule, and #59 finds that out before anybody uses it. If it happens all the
    /// same, the partner sees the line and doesn't believe the refusal.
    /// </summary>
    [Fact]
    public async Task What_is_booked_too_late_is_shown_beside_the_refusal()
    {
        var payment = new Payment(_payer.Account, _recipient, "100.00");
        var sending = OrderAsync(_client, _payer.Token, payment, _clock);
        (await _core.ArrivesAsync()).TimeOut();
        await sending;
        _clock.Advance(7 * Minute);
        Assert.Equal(("RJCT", "TM01"), await AskedAsync(payment));

        await Server.Bank.AskCoreAsync(async core => await core.BookAsync(
            new("payzo", payment.Reference, await LinkOfAsync(payment.From), "jasmine", payment.To, 100, "SYP", NotAfter: DateTimeOffset.MaxValue), TestContext.Current.CancellationToken));

        var asked = await AskAsync(_client, payment, clock: _clock);
        Assert.Equal(("RJCT", "TM01"), Said(asked));
        Assert.Contains("""<Amt Ccy="SYP">100.00</Amt><CdtDbtInd>DBIT</CdtDbtInd>""", asked.Lines, StringComparison.Ordinal);
    }

    /// <summary>
    /// The courses of <c>orders.py</c>, on the gateway's side: messages come again, calls end in every way or not at all, the
    /// core system carries orders out in any order and as late as it likes, money comes and goes, and the partner asks in
    /// between. Whatever the gateway says is true for good.
    /// </summary>
    [Fact]
    public async Task Whatever_happens_the_gateway_never_calls_a_payment_refused_that_moves_money() => await Randomly.CheckAsync(
        Courses,
        smaller: course => Randomly.WithoutOne(course.Steps).Select(steps => course with { Steps = steps }),
        holds: IsTrueAsync,
        count: 40);

    private enum Step
    {
        /// <summary>The partner sends the order, for the first time or again.</summary>
        Order,

        /// <summary>The core system carries out the oldest order that waits.</summary>
        WorkOldest,
        WorkNewest,

        /// <summary>The gateway gives up on the newest call, or the partner hangs up. The order goes on waiting.</summary>
        TimeOut,
        HangUp,
        Ask,
        AMinuteLater,
        ThreeMinutesLater,
        MoneyArrives,
    }

    private sealed record Course(bool HasMoney, IReadOnlyList<Step> Steps)
    {
        public override string ToString() => $"{(HasMoney ? "With" : "Without")} money: {string.Join(", ", Steps)}";
    }

    private static readonly Gen<Course> Courses =
        from hasMoney in Gen.Frequency((2, Gen.Constant(true)), (1, Gen.Constant(false)))
        from steps in Gen.ListOf(
            Gen.Frequency(
                (4, Gen.Constant(Step.Order)), (2, Gen.Constant(Step.WorkOldest)), (1, Gen.Constant(Step.WorkNewest)), (3, Gen.Constant(Step.TimeOut)), (1, Gen.Constant(Step.HangUp)),
                (3, Gen.Constant(Step.Ask)), (1, Gen.Constant(Step.AMinuteLater)), (3, Gen.Constant(Step.ThreeMinutesLater)), (1, Gen.Constant(Step.MoneyArrives))),
            12)
        select new Course(hasMoney, [Step.Order, .. steps]);

    private async Task IsTrueAsync(Course course)
    {
        await SetMoneyAsync(course.HasMoney ? 1 : 0);
        var payment = new Payment(_payer.Account, _recipient, "1.00");
        var calls = new List<(WaitingOrder Order, Task<BankAnswer> Sending, CancellationTokenSource HangUp)>();
        var said = new List<string>();
        try
        {
            foreach (var step in course.Steps)
            {
                await TakeAsync(step);
            }

            // Everything that is still waiting gets its turn, and all time runs out. Then there has to be an answer.
            while (_core.Queue is not [])
            {
                await TakeAsync(Step.WorkOldest);
            }

            _clock.Advance(10 * Minute);
            await TakeAsync(Step.Ask);
            Assert.Contains(said[^1], (string[])["ACCC", "RJCT"]);
        }
        finally
        {
            foreach (var (_, _, hangUp) in calls)
            {
                await hangUp.CancelAsync();
                hangUp.Dispose();
            }
        }

        async Task TakeAsync(Step step)
        {
            switch (step)
            {
                case Step.Order:
                    // The person's token lasts for five minutes, and Payzo gets a new one each time.
                    _payer = await RenewAsync(_client, _payer);
                    var (hangUp, answered) = (new CancellationTokenSource(), new CancellationTokenSource());
                    var sending = OrderAsync(_client, _payer.Token, payment, _clock, cancellationToken: hangUp.Token);
                    var arrives = _core.ArrivesAsync(answered.Token);
                    if (await Task.WhenAny(sending, arrives) == arrives)
                    {
                        calls.Add((await arrives, sending, hangUp));
                        break;
                    }

                    // It never got as far as the core system.
                    await answered.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => arrives);
                    await HearAsync(await sending);
                    break;
                case Step.WorkOldest or Step.WorkNewest when _core.Queue is [var oldest, ..] and [.., var newest]:
                    var worked = step == Step.WorkOldest ? oldest : newest;
                    var isAwaited = !worked.Left.Task.IsCompleted;
                    await _core.WorkAsync(_bank, worked);
                    if (isAwaited)
                    {
                        await HearAsync(await calls.Single(call => call.Order == worked).Sending);
                    }

                    break;
                case Step.TimeOut when calls is [.., var (last, waits, _)] && !waits.IsCompleted:
                    last.TimeOut();
                    await waits;
                    break;
                case Step.HangUp when calls is [.., var (last, waits, itsEnd)] && !waits.IsCompleted:
                    await itsEnd.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waits);
                    await last.IsLeftAsync();
                    break;
                case Step.Ask:
                    await HearAsync(await AskAsync(_client, payment, clock: _clock));
                    break;
                case Step.AMinuteLater:
                    _clock.Advance(Minute);
                    break;
                case Step.ThreeMinutesLater:
                    _clock.Advance(3 * Minute);
                    break;
                case Step.MoneyArrives:
                    await SetMoneyAsync(1);
                    break;
            }

            // Also what was said earlier has to be true now.
            var isBooked = await Server.AskAsync($"select count(*) from core.bookings where reference = '{payment.Reference}'", "test_bank_core") == "1";
            Assert.False(isBooked && said.Contains("RJCT"), "The gateway had said that the payment is refused, and the money has moved.");
        }

        async Task HearAsync(BankAnswer answer)
        {
            Assert.Equal(HttpStatusCode.OK, answer.Http);
            var isBooked = await Server.AskAsync($"select count(*) from core.bookings where reference = '{payment.Reference}'", "test_bank_core") == "1";
            Assert.Contains(answer.Status, (string[])["ACCC", "RJCT", "PDNG"]); // never "I don't know it"
            Assert.True(isBooked || answer.Status != "ACCC", "The gateway says that the money is there, and nothing is booked.");
            Assert.True(!isBooked || answer.Status != "RJCT", "The gateway says that the payment is refused, and the money has moved.");
            Assert.True(said.LastOrDefault(word => word != "PDNG") is not { } final || final == answer.Status, $"First it said {string.Join(", ", said)}, and now {answer.Status}.");
            said.Add(answer.Status!);
        }
    }

    private async Task<(string? Status, string? Reason)> AskedAsync(Payment payment) => Said(await AskAsync(_client, payment, clock: _clock));

    /// <summary>Lets the payer have exactly this much, by the bank's own hand.</summary>
    private async Task SetMoneyAsync(decimal amount) => await Server.AskAsync(
        $"""
        with now_there as (select coalesce(sum(case when to_account = '{_payer.Account}' then amount else -amount end), 0) as money from core.bookings where '{_payer.Account}' in (from_account, to_account))
        insert into core.bookings (id, arrival_id, bank, to_bank, partner, reference, from_account, to_account, amount, is_from_gateway, booked_at)
        select gen_random_uuid(), gen_random_uuid(), 'jasmine', 'jasmine', '', 'SET-' || left(gen_random_uuid()::text, 30),
          case when money > {amount} then '{_payer.Account}' else '{TestAccounts.TestMoney}' end, case when money > {amount} then '{TestAccounts.TestMoney}' else '{_payer.Account}' end,
          abs(money - {amount}), false, now()
        from now_there where money <> {amount}
        """, "test_bank_core");

    private Task<string> LinkOfAsync(string account) => Server.Bank.AtTheCounterAsync(counter => counter.LinkAsync("jasmine", account, TestContext.Current.CancellationToken));
}
