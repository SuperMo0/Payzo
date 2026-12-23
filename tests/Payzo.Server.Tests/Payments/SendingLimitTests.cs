using System.Net;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// How much somebody can send in a day and in a month: 50,000 and 300,000 lira. A thief, or somebody who talks a person into
/// paying, gets no more than that.
/// </summary>
public sealed class SendingLimitTests(PayzoServer server)
{
    /// <summary>In hundredths.</summary>
    private const long Lira = 100;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Somebody_sees_what_they_can_still_send_before_they_pay()
    {
        await using var stage = Stage.Build(server, at: NextMonth.AddDays(14));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var before = await payer.Browser.GetAsync("/sending-limit");
        Assert.Equal((HttpStatusCode.OK, "SYP"), (before.Status, before.Body.GetProperty("currency").GetString()));
        Assert.Equal((50_000 * Lira, 300_000 * Lira), (MostIn(before, "today"), MostIn(before, "thisMonth")));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(before.Body));

        var intent = await payer.PrepareAsync(recipient.Phone, 12_000 * Lira);
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(intent.Body.GetProperty("sendingLimit"))); // nothing is approved yet
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent.Body.GetProperty("id").GetGuid())).Status);

        var left = (38_000 * Lira, "day", 38_000 * Lira, 288_000 * Lira);
        Assert.Equal(left, await LimitAsync(payer));
        var next = (await payer.PrepareAsync(recipient.Phone, 100)).Body;
        Assert.Equal(left, LimitIn(next.GetProperty("sendingLimit")));
        Assert.Equal(left, LimitIn((await payer.Browser.GetAsync($"/payment-intents/{next.GetProperty("id").GetGuid()}")).Body.GetProperty("sendingLimit")));

        // Whoever gets money has sent nothing.
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(recipient));
    }

    [Fact]
    public async Task A_payment_over_the_limit_is_refused_before_anybody_approves_it_and_what_is_left_can_be_sent()
    {
        await using var stage = Stage.Build(server, at: NextMonth.AddDays(14));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var tooMuch = await payer.PrepareAsync(recipient.Phone, (50_000 * Lira) + 1);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (tooMuch.Status, tooMuch.Problem));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), LimitIn(tooMuch.Body.GetProperty("sendingLimit")));

        // Both fit, each for itself. They were prepared in two windows.
        var (first, second) = (await payer.IntentAsync(recipient, 30_000 * Lira), await payer.IntentAsync(recipient, 25_000 * Lira));
        var paid = await payer.ApproveAsync(first);
        Assert.Equal(HttpStatusCode.Created, paid.Status);
        var refused = await payer.ApproveAsync(second);
        Assert.Equal((HttpStatusCode.Conflict, "over-limit"), (refused.Status, refused.Problem));
        Assert.Equal((20_000 * Lira, "day", 20_000 * Lira, 270_000 * Lira), LimitIn(refused.Body.GetProperty("sendingLimit")));

        // Exactly what is left goes through, and then nothing does.
        Assert.Equal("over-limit", (await payer.PrepareAsync(recipient.Phone, (20_000 * Lira) + 1)).Problem);
        await payer.PayAsync(recipient, 20_000 * Lira);
        Assert.Equal((0, "day", 0, 250_000 * Lira), LimitIn((await payer.PrepareAsync(recipient.Phone, 1)).Body.GetProperty("sendingLimit")));

        // Whoever approves the first one again hears what became of it, and nothing about a limit.
        var again = await payer.ApproveAsync(first);
        Assert.Equal((HttpStatusCode.Created, paid.Body.GetProperty("id").GetGuid()), (again.Status, again.Body.GetProperty("id").GetGuid()));
        var payerId = await stage.IdOfAsync(payer);
        Assert.Equal("2 5000000", await stage.AskAsync($"select count(*) || ' ' || sum(amount) from payments.payments where customer_id = '{payerId}'"));
        Assert.Equal("3", await stage.AskAsync($"select count(*) from payments.intents where customer_id = '{payerId}'")); // what was refused isn't kept
    }

    /// <summary>
    /// A day begins at midnight in Damascus, when it is still nine in the evening in UTC. So does a month. The limits here are
    /// small, so that both of them count within three days.
    /// </summary>
    [Fact]
    public async Task Days_and_months_begin_at_midnight_in_Damascus()
    {
        await using var stage = Stage.Build(
            server, at: NextMonth.AddMinutes(-2), settings: [("Payments:MostSentADay", "1000"), ("Payments:MostSentAMonth", "1500")]);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        await PaidAsync(1_000);
        var before = (await payer.Browser.GetAsync("/sending-limit")).Body;
        Assert.Equal((0, "day", 0, 500), LimitIn(before));
        Assert.Equal((NextMonth, NextMonth), (RenewsAt(before, "today"), RenewsAt(before, "thisMonth")));

        stage.Clock.SetUtcNow(NextMonth.AddMilliseconds(-1));
        Assert.Equal((0, "day", 0, 500), await LimitAsync(payer));
        stage.Clock.SetUtcNow(NextMonth);
        Assert.Equal((1_000, "day", 1_000, 1_500), await LimitAsync(payer));
        await PaidAsync(1_000);

        // Midnight in UTC, and the last moment of this day in Damascus.
        foreach (var sameDay in (DateTimeOffset[])[NextMonth.AddHours(3), NextMonth.AddDays(1).AddMilliseconds(-1)])
        {
            await GoToAsync(sameDay);
            Assert.Equal((0, "day", 0, 500), await LimitAsync(payer));
        }

        // From the second day on, less is left for the month than for the day.
        await GoToAsync(NextMonth.AddDays(1));
        Assert.Equal((500, "month", 1_000, 500), await LimitAsync(payer));
        Assert.Equal((500, "month", 1_000, 500), LimitIn((await payer.PrepareAsync(recipient.Phone, 501)).Body.GetProperty("sendingLimit")));
        await PaidAsync(500);
        var nothing = (await payer.Browser.GetAsync("/sending-limit")).Body;
        Assert.Equal((0, "month", 500, 0), LimitIn(nothing));
        Assert.Equal((NextMonth.AddDays(2), NextMonth.AddMonths(1)), (RenewsAt(nothing, "today"), RenewsAt(nothing, "thisMonth")));

        async Task PaidAsync(long amount) => Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(recipient, amount)));

        async Task GoToAsync(DateTimeOffset then)
        {
            stage.Clock.SetUtcNow(then);
            await payer.Browser.UnlockAsync();
        }
    }

    /// <summary>
    /// Two minutes before midnight somebody pays, and the bank never hears of it. After midnight nobody knows yet what became of
    /// it, and then it is refused. It belongs to the day and the month in which it was approved.
    /// </summary>
    [Theory]
    [InlineData(14, 270_000)] // in the middle of a month
    [InlineData(0, 300_000)] // with midnight, a new month begins too
    public async Task A_payment_counts_when_it_was_approved_and_no_more_once_it_is_refused(int day, long leftInTheNewDaysMonth)
    {
        var midnight = NextMonth.AddDays(day);
        await using var stage = Stage.Build(server, at: midnight - (2 * Minute));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 30_000 * Lira);
        stage.Messenger.Orders = Messenger.Lost;
        await stage.TurnAsync(payment);
        Assert.Equal((20_000 * Lira, "day", 20_000 * Lira, 270_000 * Lira), await LimitAsync(payer));

        stage.Clock.SetUtcNow(midnight);
        Assert.Equal("checking", await stage.TurnAsync(payment));
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, leftInTheNewDaysMonth * Lira), await LimitAsync(payer));

        Assert.Equal("refused", (await stage.WaitAsync(payment, 17 * Minute))[^1].State);
        await payer.Browser.UnlockAsync();
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>
    /// The money of a payment that was refused or came back is there again, so it can be sent again. All others have left, or may
    /// have.
    /// </summary>
    [Fact]
    public async Task Only_what_was_refused_or_came_back_does_not_count()
    {
        await using var stage = Stage.Build(server, at: NextMonth.AddDays(14));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 12_000 * Lira);

        foreach (var (state, counts) in ((string, bool)[])
            [("sending", true), ("checking", true), ("settled", true), ("completed", true), ("stopped", true), ("refused", false), ("returned", false)])
        {
            await stage.AskAsync($"update payments.payments set state = '{state}' where id = '{payment}'");

            var (today, month) = counts ? (38_000 * Lira, 288_000 * Lira) : (50_000 * Lira, 300_000 * Lira);
            Assert.Equal((state, (today, "day", today, month)), (state, await LimitAsync(payer)));
            Assert.Equal((state, null), (state, (await payer.PrepareAsync(recipient.Phone, today)).Problem));
            Assert.Equal((state, "over-limit"), (state, (await payer.PrepareAsync(recipient.Phone, today + 1)).Problem));
        }
    }

    /// <summary>The limit is for a person and not for an account: whoever links a second bank can't send twice as much.</summary>
    [Fact]
    public async Task All_accounts_of_a_person_count_together()
    {
        await using var stage = Stage.Build(server, at: NextMonth.AddDays(14));
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.LinkAsync(stage.Bank, "cloud")).Status);
        var second = payer with { Account = (await payer.Browser.GetAsync("/linked-accounts")).Body[1].GetProperty("id").GetGuid() };

        await payer.PayAsync(recipient, 30_000 * Lira);

        Assert.Equal("over-limit", (await second.PrepareAsync(recipient.Phone, (20_000 * Lira) + 1)).Problem);
        await second.PayAsync(recipient, 20_000 * Lira);
        Assert.Equal((0, "day", 0, 250_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>
    /// Fifty at once, half of them at each of two copies of the server. Each has a little over 3,000 lira, so sixteen of them fit
    /// into 50,000, whichever these are. The PIN is right each time without anybody looking, because a person gets only ten
    /// looks at it in a minute.
    /// </summary>
    [Theory]
    [InlineData("day", "5000000", "30000000")]
    [InlineData("month", "30000000", "5000000")]
    public async Task Fifty_payments_approved_at_the_same_moment_on_two_servers_never_go_over_the_limit(string limit, string mostADay, string mostAMonth)
    {
        var clock = new FakeTimeProvider(NextMonth.AddDays(14));
        (string, string)[] settings =
            [server.QuietDatabase, ("Payments:MostSentADay", mostADay), ("Payments:MostSentAMonth", mostAMonth), ("Payments:MostUnderway", "100")];
        await using var one = server.StartWith(Trust, clock, settings);
        await using var other = server.StartWith(Trust, clock, settings);
        var (payer, recipient) = (await server.NewPersonAsync(copy: one.Http), await server.NewPersonAsync(copy: one.Http));
        var intents = new List<Guid>();
        for (var i = 1; i <= 50; i++)
        {
            intents.Add(await payer.IntentAsync(recipient, (3_000 * Lira) + i)); // never the same twice, because that is refused too
        }

        var answers = await Task.WhenAll(intents.Select(
            (intent, i) => (payer with { Browser = payer.Browser.Copy(i % 2 == 0 ? one.Http : other.Http) }).ApproveAsync(intent)));

        Assert.Equal((16, 34), (answers.Count(answer => answer.Status == HttpStatusCode.Created), answers.Count(answer => answer.Problem == "over-limit")));
        var sent = answers.Where(answer => answer.Status == HttpStatusCode.Created).Sum(answer => answer.Body.GetProperty("amount").GetInt64());
        var left = await LimitAsync(payer);
        Assert.Equal((5_000_000 - sent, limit), (left.Left, left.Kind));

        static void Trust(IServiceCollection services) => services.AddScoped<IApprovals, AnyPinPays>();
    }

    /// <summary>
    /// The bank has limits of its own. It says so only once it has the payment, so the person reads that their bank refused it, and
    /// it isn't Payzo's limit that they meet.
    /// </summary>
    [Fact]
    public async Task A_refusal_because_of_the_banks_own_limit_comes_from_the_bank()
    {
        await using var stage = Stage.Build(server, core: right => new Strict(right), at: NextMonth.AddDays(14));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());

        var payment = await payer.PayAsync(recipient, 12_000 * Lira); // Payzo has nothing against it

        Assert.Equal("refused", await stage.TurnAsync(payment));
        Assert.Equal("overBankLimit", (await payer.Browser.GetAsync($"/payments/{payment}")).Body.GetProperty("reason").GetString());
        Assert.Equal((50_000 * Lira, "day", 50_000 * Lira, 300_000 * Lira), await LimitAsync(payer));
    }

    /// <summary>The next time that a month begins in Damascus. That has been three hours ahead of UTC all year since 2022.</summary>
    private static DateTimeOffset NextMonth { get; } =
        new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.FromHours(3)).AddMonths(1);

    private static async Task<(long Left, string? Kind, long Today, long ThisMonth)> LimitAsync(Person person) =>
        LimitIn((await person.Browser.GetAsync("/sending-limit")).Body);

    private static (long Left, string? Kind, long Today, long ThisMonth) LimitIn(JsonElement limit) => (
        limit.GetProperty("left").GetInt64(), limit.GetProperty("kind").GetString(),
        limit.GetProperty("today").GetProperty("left").GetInt64(), limit.GetProperty("thisMonth").GetProperty("left").GetInt64());

    private static long MostIn(Answer answer, string period) => answer.Body.GetProperty(period).GetProperty("most").GetInt64();

    private static DateTimeOffset RenewsAt(JsonElement limit, string period) => limit.GetProperty(period).GetProperty("renewsAt").GetDateTimeOffset();

    /// <summary>Takes every PIN for a payment. For everything else it is as strict as always.</summary>
    private sealed class AnyPinPays(Proofs right) : IApprovals
    {
        public Task<IResult> AskPhoneAsync(ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
            right.AskPhoneAsync(subject, context, cancellationToken);

        public Task<ApprovalCheck> CheckAsync(Proof proof, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
            subject.IsPayment ? Task.FromResult(new ApprovalCheck(new Approval(subject, "", ApprovedWith.Pin))) : right.CheckAsync(proof, subject, context, cancellationToken);

        public Task<IResult?> WhyNoPaymentAsync(CancellationToken cancellationToken) => right.WhyNoPaymentAsync(cancellationToken);
    }

    /// <summary>A bank whose customer has sent as much today as it allows.</summary>
    private sealed class Strict(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken) => Task.FromResult(new BookingAnswer(BookingOutcome.OverLimit));
    }
}
