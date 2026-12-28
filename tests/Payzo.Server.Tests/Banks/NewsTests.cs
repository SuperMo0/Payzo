using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Payments;
using TestBank.Controls;
using TestBank.Core;
using static Payzo.Server.Tests.Banks.Partner;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The gateway tells a partner by itself what happens to its payments (ADR 0004). It writes each message down first, and sends it until the partner
/// has it. Here the partner is a pretend one, which can be slow, silent or wrong. That Payzo understands the messages is in
/// <see cref="BankSpeaksTests"/>.
/// </summary>
public sealed class NewsTests(PayzoServer server) : PaymentsByHand(server)
{
    private const string Tell = "TellPartners";
    private const string LookThroughDays = "LookThroughDays";
    private const string Database = "test_bank_gateway_news";

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private LogLines Log { get; } = new();

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>As it runs in a bank: nobody tells it when to look.</summary>
    [Fact]
    public async Task A_partner_hears_by_itself_what_happened_to_its_payment()
    {
        await using var partner = await PretendPartner.StartAsync();
        await using var bank = await StartAsync(partner, clock: null);
        var (client, payer) = (bank.NewClient(Ours), await LinkHereAsync());
        var payment = await ToCloudAsync(payer);

        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment)).Status);

        await Waiting.UntilAsync(() => Task.FromResult(partner.About(payment.Reference).Length == 3));
        Assert.Equal(["camt.054.001.08 cloud CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment));
    }

    /// <summary>
    /// Each line of both banks, and how it ended. Each says the same as the bank's answer to a question, and it is signed like that one. However often the
    /// gateway looks again, it is told once.
    /// </summary>
    [Fact]
    public async Task Each_line_and_each_ending_is_told_once()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var (paid, refused) = (await ToCloudAsync(payer, "1250.50"), new Payment(payer.Account, await OpenAsync(), "250000.01"));
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, paid, clock)).Status);
        Assert.Equal("RJCT", (await OrderAsync(client, payer.Token, refused, clock)).Status);
        Assert.Empty(partner.About(paid.Reference)); // whoever orders doesn't wait for this

        for (var looks = 0; looks < 4; looks++)
        {
            await bank.RunAsync(Tell);
            clock.Advance(Hour);
        }

        Assert.Equal(["camt.054.001.08 cloud CRDT 1250.50", "camt.054.001.08 jasmine DBIT 1250.50", "pain.002.001.10 ACCC"], Said(partner, paid));
        Assert.Equal(["pain.002.001.10 RJCT AM04"], Said(partner, refused));
        var lines = partner.About(paid.Reference).Select(one => one.Line).OfType<string>().Order(StringComparer.Ordinal);
        Assert.Equal(
            ((string[])[ReferenceIn((await AskAsync(client, paid, clock: clock)).Lines!)!, ReferenceIn((await AskAsync(client, paid, bank: "cloud", clock)).Lines!)!]).Order(StringComparer.Ordinal), lines);

        var keys = await client.GetFromJsonAsync<JsonElement>(".well-known/jwks", Cancelled);
        foreach (var message in partner.About(paid.Reference))
        {
            var (header, claims) = Jws.Open(message.Jwt, keys);
            Assert.Equal(("ES256", $"{message.Kind}+jwt"), (header.GetProperty("alg").GetString(), header.GetProperty("typ").GetString()));
            Assert.Equal((Bank.Address.AbsoluteUri, "payzo"), (claims.GetProperty("iss").GetString(), claims.GetProperty("aud").GetString()));
            Assert.Equal(300, claims.GetProperty("exp").GetInt64() - claims.GetProperty("iat").GetInt64());
            Assert.Contains(paid.Uetr.ToString(), message.Text, StringComparison.Ordinal);
        }

        // What waits in the database has two account numbers and an amount in it, and a thief of the database can't read them.
        var kept = await AskGatewayAsync($"select string_agg(row_to_json(one)::text, ' ') from gateway.news one where reference = '{paid.Reference}'");
        Assert.Contains(paid.Reference, kept, StringComparison.Ordinal);
        foreach (var secret in (string[])[paid.From, paid.To, "1250.5"])
        {
            Assert.DoesNotContain(secret, kept, StringComparison.Ordinal);
        }
    }

    /// <summary>The money has left, the other bank can't add it, and later it is back. Each of these is told when it happens, and the ending comes last.</summary>
    [Fact]
    public async Task Money_that_comes_back_before_it_arrived_is_told_when_it_is_back()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock, settings: Controls);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        await TellBankAsync(bank, "jasmine", payer.Account, new(GivesBack: new(AfterSeconds: 40)));
        Assert.Equal("ACSC", (await OrderAsync(client, payer.Token, payment, clock)).Status);

        await RunForAsync(bank, clock, 39 * Second);
        Assert.Equal(["camt.054.001.08 jasmine DBIT 100.00"], Said(partner, payment));

        await RunForAsync(bank, clock, 6 * Second);
        Assert.Equal(["camt.054.001.08 jasmine CRDT 100.00 AC04", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 RJCT"], Said(partner, payment));
    }

    /// <summary>
    /// The partner has given up on the call, and the core system carries out the order much later. That is when messages matter most: the partner
    /// asks only once a minute by then.
    /// </summary>
    [Fact]
    public async Task An_order_that_nobody_waits_for_any_more_is_told_within_seconds_after_it_was_booked()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (core, clock) = (new SlowCore(), Waiting.InMinutes(0));
        await using var bank = await StartAsync(partner, clock, core.Replace);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        var order = await OrderAndHangUpAsync(client, core, payer, payment, clock);

        await RunForAsync(bank, clock, 80 * Second);
        Assert.Empty(partner.About(payment.Reference));

        await core.WorkAsync(bank, order);
        await RunForAsync(bank, clock, 2 * Second);
        Assert.Equal(["camt.054.001.08 jasmine CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment));
    }

    /// <summary>
    /// The payer's bank knows already that the money has arrived, and the recipient's bank doesn't show it yet. So this isn't over: nobody would hear of
    /// that line before the next look at the day.
    /// </summary>
    [Fact]
    public async Task The_gateway_goes_on_looking_until_the_recipients_bank_shows_the_money_too()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, isHidden) = (Waiting.InMinutes(0), true);
        await using var bank = await StartAsync(partner, clock, services => services.AddKeyedScoped<ICoreSystem>("cloud", (provider, _) =>
            new Hides(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "cloud"), () => isHidden)));
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment, clock)).Status);
        await RunForAsync(bank, clock, 5 * Second);
        Assert.Equal(["camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment));

        isHidden = false;
        await RunForAsync(bank, clock, 2 * Second);
        Assert.Equal(["camt.054.001.08 cloud CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment));
    }

    /// <summary>What was never carried out is refused when its time is over, and nobody has to ask for that.</summary>
    [Fact]
    public async Task An_order_that_ran_out_is_told_as_refused()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (core, clock) = (new SlowCore(), Waiting.InMinutes(0));
        await using var bank = await StartAsync(partner, clock, core.Replace);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        await OrderAndHangUpAsync(client, core, payer, payment, clock);

        await RunForAsync(bank, clock, 5.9 * Minute, step: 6 * Second);
        Assert.Empty(partner.About(payment.Reference)); // it counts for five minutes, and the core system has another one for what it has begun

        await RunForAsync(bank, clock, Minute, step: 6 * Second);
        Assert.Equal(["pain.002.001.10 RJCT TM01"], Said(partner, payment));
    }

    /// <summary>The program has booked and answered, and stops before it has written down what to tell.</summary>
    [Fact]
    public async Task What_was_booked_before_the_program_stopped_is_told_by_the_next_one()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        await using (var stops = await StartAsync(partner, clock))
        {
            using var client = stops.NewClient(Ours);
            Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment, clock)).Status);
        }

        await using var next = await StartAsync(partner, clock);
        await next.RunAsync(Tell);

        Assert.Equal(3, partner.About(payment.Reference).Length);
    }

    /// <summary>
    /// The program has sent its messages and stops before it has heard an answer, so it can't know whether they got there. They come again with the same
    /// number and the same text, and the partner sees that it has them.
    /// </summary>
    [Fact]
    public async Task What_was_sent_when_the_program_stopped_comes_again_with_the_same_number_and_the_same_text()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, answers) = (Waiting.InMinutes(0), new TaskCompletionSource<IResult>());
        await using var stops = await StartAsync(partner, clock);
        await using var next = await StartAsync(partner, clock);
        using var client = stops.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        await OrderAsync(client, payer.Token, payment, clock);
        partner.Answers = _ => answers.Task;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        var telling = stops.RunAsync(Tell, stop.Token);
        await Waiting.UntilAsync(() => Task.FromResult(partner.About(payment.Reference).Length == 3));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => telling);
        answers.SetResult(Results.NoContent());

        clock.Advance(29 * Second);
        await next.RunAsync(Tell);
        Assert.Equal(3, partner.About(payment.Reference).Length); // perhaps the other copy is still at it
        clock.Advance(Second);
        await next.RunAsync(Tell);

        var came = partner.About(payment.Reference).GroupBy(one => (one.Number, one.Kind, one.Text)).ToList();
        Assert.Equal([2, 2, 2], came.Select(same => same.Count()));
        Assert.All(came, same => Assert.Equal(2, same.Select(one => one.Jwt).Distinct().Count())); // the signature and its time are new
        clock.Advance(Hour);
        await next.RunAsync(Tell);
        Assert.Equal(6, partner.About(payment.Reference).Length);
    }

    /// <summary>Two copies of the gateway look at the same moment, and while one of them waits for the partner, the other one leaves its messages alone.</summary>
    [Fact]
    public async Task Two_copies_of_the_gateway_bring_each_message_once()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, answers) = (Waiting.InMinutes(0), new TaskCompletionSource<IResult>());
        await using var one = await StartAsync(partner, clock);
        await using var other = await StartAsync(partner, clock);
        using var client = one.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payments = new List<Payment>();
        for (var i = 0; i < 4; i++)
        {
            payments.Add(await ToCloudAsync(payer));
            await OrderAsync(client, payer.Token, payments[^1], clock);
        }

        partner.Answers = _ => answers.Task;
        var both = Task.WhenAll(one.RunAsync(Tell), other.RunAsync(Tell));
        await Waiting.UntilAsync(() => Task.FromResult(payments.Any(payment => partner.About(payment.Reference) is not [])));
        clock.Advance(Second);
        var again = Task.WhenAll(one.RunAsync(Tell), other.RunAsync(Tell));
        answers.SetResult(Results.NoContent());
        await Task.WhenAll(both, again);
        clock.Advance(Second);
        await Task.WhenAll(one.RunAsync(Tell), other.RunAsync(Tell));

        Assert.All(payments, payment => Assert.Equal(["camt.054.001.08 cloud CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment)));
    }

    /// <summary>One partner takes our messages and never answers. Nobody else hears anything later because of it.</summary>
    [Fact]
    public async Task A_partner_that_is_silent_holds_up_no_other_one()
    {
        await using var silent = await PretendPartner.StartAsync();
        await using var partner = await PretendPartner.StartAsync();
        var (clock, answers) = (Waiting.InMinutes(0), new TaskCompletionSource<IResult>());
        silent.Answers = _ => answers.Task;
        var certificate = KeysTests.NewCertificate(subject: "CN=another");
        (string, string)[] both =
        [
            ("Gateway:Partners:1:Id", "another"),
            ("Gateway:Partners:1:Name:Ar", "تطبيق آخر"),
            ("Gateway:Partners:1:Name:En", "Another app"),
            ("Gateway:Partners:1:ReturnAddresses:0", ReturnTo),
            ("Gateway:Partners:1:KeysAddress", Server.Bank.Services.GetRequiredService<IConfiguration>()["Gateway:Partners:0:KeysAddress"]!),
            ("Gateway:Partners:1:Certificates:0", X509Certificate2.CreateFromPem(certificate).ExportCertificatePem()),
        ];
        // People link their accounts at a copy that knows both partners, and the real time.
        await using var pages = (await Server.BankOfItsOwnAsync("test_bank_gateway_news_for_two")).Another(settings: both);
        await pages.PrepareAsync();
        Bank = pages;
        await using var bank = pages.Another(
            clock, settings: [pages.ItsName, .. both, ("Gateway:Partners:0:MessagesAddress", silent.Address), ("Gateway:Partners:1:MessagesAddress", partner.Address)]);
        using var client = bank.NewClient(Ours);
        using var theirClient = bank.NewClient(X509Certificate2.CreateFromPem(certificate, certificate));
        var (payer, theirPayer) = (await LinkAsync(client), await LinkAsync(theirClient, "another"));
        var (ours, theirs) = (await ToCloudAsync(payer), await ToCloudAsync(theirPayer));
        await OrderAsync(client, payer.Token, ours, clock);
        await OrderAsync(theirClient, theirPayer.Token, theirs, clock, "another");

        var first = bank.RunAsync(Tell);
        await Waiting.UntilAsync(() => Task.FromResult(partner.About(theirs.Reference).Length == 3));
        Assert.NotEmpty(silent.About(ours.Reference));
        Assert.False(first.IsCompleted);
        var second = await ToCloudAsync(theirPayer);
        await OrderAsync(theirClient, theirPayer.Token, second, clock, "another");
        clock.Advance(Second);
        await bank.RunAsync(Tell).WaitAsync(TimeSpan.FromSeconds(20), Cancelled);

        Assert.Equal(3, partner.About(second.Reference).Length);
        Assert.Empty(partner.About(ours.Reference)); // and nobody hears of the payments of somebody else
        Assert.Empty(silent.About(theirs.Reference));
        answers.SetResult(Results.NoContent());
        await first;
    }

    /// <summary>The payer's bank says nothing. The other one speaks for itself, and the partner hears that the money is there.</summary>
    [Fact]
    public async Task A_bank_that_is_silent_holds_up_neither_the_other_one_nor_what_it_says_later()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock, settings: Controls);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        await TellBankAsync(bank, "jasmine", payer.Account, new(IsSilent: true));
        using var hangsUp = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        var ordering = OrderAsync(client, payer.Token, payment, clock, cancellationToken: hangsUp.Token);
        await Waiting.UntilAsync(async () => await Server.AskAsync($"select count(*) from core.bookings where reference = '{payment.Reference}'", "test_bank_core") == "1");
        await hangsUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ordering);

        for (var looks = 0; partner.About(payment.Reference) is []; looks++)
        {
            Assert.True(looks < 10, "Nobody hears what the other bank says.");
            var telling = bank.RunAsync(Tell);
            if (await Task.WhenAny(telling, Task.Delay(2 * Second, Cancelled)) != telling)
            {
                clock.Advance(5 * Second); // so long it waits for a bank, and by now the other one has answered
            }

            await telling;
            clock.Advance(Second);
        }

        Assert.Equal(["camt.054.001.08 cloud CRDT 100.00"], Said(partner, payment));

        await TellBankAsync(bank, "jasmine", payer.Account, new());
        await RunForAsync(bank, clock, 5 * Second);
        Assert.Equal(["camt.054.001.08 cloud CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment));
    }

    /// <summary>
    /// While a bank's system hangs, people's own orders wait there too. So the gateway doesn't come with a question about every payment at once.
    /// </summary>
    [Fact]
    public async Task A_bank_that_hangs_gets_only_a_few_questions_at_the_same_moment()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, hangs) = (Waiting.InMinutes(0), new Hangs.Switch());
        await using var bank = await StartAsync(partner, clock, services => services.AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) =>
            new Hangs(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"), hangs)));
        using var client = bank.NewClient(Ours);
        var (payer, recipient, payments) = (await LinkHereAsync(), await OpenAsync(), new List<Payment>());
        for (var i = 0; i < 14; i++)
        {
            payments.Add(new Payment(payer.Account, recipient, "1.00"));
            await OrderAsync(client, payer.Token, payments[^1], clock);
        }

        hangs.IsOn = true;
        var telling = bank.RunAsync(Tell);
        await Waiting.UntilAsync(() => Task.FromResult(hangs.Asking >= 10));
        await Task.Delay(300, Cancelled); // time for one more, if nothing held it back
        Assert.Equal(10, hangs.Asking);

        hangs.IsOver.SetResult();
        await telling;
        Assert.All(payments, payment => Assert.Equal(3, partner.About(payment.Reference).Length));
    }

    /// <summary>A second later, then two, four and so on, and after a while once an hour. Once the partner has it, that is over.</summary>
    [Fact]
    public async Task A_message_that_did_not_get_there_comes_again_and_each_time_a_little_later()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "250000.01"); // one message: it is refused
        await OrderAsync(client, payer.Token, payment, clock);
        partner.Answers = _ => Task.FromResult(Results.StatusCode(500));
        await bank.RunAsync(Tell);

        var tries = 1;
        foreach (var seconds in (int[])[1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 3600, 3600])
        {
            Assert.Equal((seconds, tries), (seconds, partner.About(payment.Reference).Length));
            clock.Advance((seconds * Second) - TimeSpan.FromMilliseconds(1));
            await bank.RunAsync(Tell);
            Assert.Equal((seconds, tries), (seconds, partner.About(payment.Reference).Length));
            clock.Advance(TimeSpan.FromMilliseconds(1));
            partner.Answers = _ => Task.FromResult(tries < 15 ? Results.StatusCode(500) : Results.NoContent());
            tries++;
            await bank.RunAsync(Tell);
        }

        Assert.Single(partner.About(payment.Reference).Select(one => (one.Number, one.Text)).Distinct());
        Assert.Contains(Log.All, line => line.Contains("1 messages didn't get to partner payzo yet: 500. They are sent again.", StringComparison.Ordinal));
        clock.Advance(TimeSpan.FromDays(1));
        await bank.RunAsync(Tell);
        Assert.Equal(15, partner.About(payment.Reference).Length);
    }

    /// <summary>The partner can't take one of the messages today. The others get there once, and don't wait for it.</summary>
    [Fact]
    public async Task A_message_that_does_not_get_there_holds_up_no_other_one()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        await OrderAsync(client, payer.Token, payment, clock);
        partner.Answers = message => Task.FromResult(message.Says.Contains("DBIT", StringComparison.Ordinal) ? Results.StatusCode(500) : Results.NoContent());

        await RunForAsync(bank, clock, 4 * Second);

        Assert.Equal(
            ["camt.054.001.08 cloud CRDT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "camt.054.001.08 jasmine DBIT 100.00", "pain.002.001.10 ACCC"],
            Said(partner, payment));
    }

    /// <summary>
    /// The partner says when to come again. That holds for everything that waits for it. Otherwise each of many messages would go there only to hear the same,
    /// and Payzo counts those that it can't check as false ones: 30 in a minute from one address.
    /// </summary>
    [Theory]
    [InlineData(503, false)]
    [InlineData(429, true)]
    public async Task When_a_partner_says_when_to_come_again_everything_for_it_waits_until_then(int status, bool isDate)
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payments = new List<Payment>();
        for (var i = 0; i < 6; i++)
        {
            await OrderNextAsync();
        }

        var until = clock.GetUtcNow() + (2 * Minute);
        partner.Answers = _ => Task.FromResult<IResult>(new Later(status, isDate ? until.ToString("R", CultureInfo.InvariantCulture) : "120"));
        await bank.RunAsync(Tell);
        var came = Count();
        Assert.InRange(came, 1, 10);

        await OrderNextAsync(); // it is new, and waits too
        await RunForAsync(bank, clock, 118 * Second, step: 2 * Second);
        Assert.Equal(came, Count());

        partner.Answers = _ => Task.FromResult(Results.NoContent());
        await RunForAsync(bank, clock, 6 * Second);
        Assert.Equal(came + (7 * 3), Count());
        Assert.All(payments, payment => Assert.Equal(3, partner.About(payment.Reference).Select(one => one.Number).Distinct().Count()));
        Assert.DoesNotContain(Log.All, line => line.Contains("isn't sent to partner", StringComparison.Ordinal));

        int Count() => payments.Sum(payment => partner.About(payment.Reference).Length);

        async Task OrderNextAsync()
        {
            payments.Add(await ToCloudAsync(payer));
            Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payments[^1], clock)).Status);
        }
    }

    /// <summary>
    /// Payzo was away for a while, and much has piled up. Nobody watches those payments any more, but somebody watches the one that was approved just now.
    /// So its messages go first, and the old ones come slowly after them. Otherwise they would use up what Payzo takes in a minute.
    /// </summary>
    [Fact]
    public async Task What_has_piled_up_holds_up_no_new_message()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        partner.Answers = _ => Task.FromResult(Results.StatusCode(502));
        var old = new List<Payment>();
        for (var i = 0; i < 5; i++)
        {
            old.Add(await ToCloudAsync(payer));
            await OrderAsync(client, payer.Token, old[^1], clock);
        }

        await bank.RunAsync(Tell);
        Assert.Equal(15, Count()); // each was tried once, and all of them are due again
        clock.Advance(4 * Minute);
        partner.Answers = _ => Task.FromResult(Results.NoContent());
        var latest = await ToCloudAsync(payer);
        await OrderAsync(client, payer.Token, latest, clock);
        await bank.RunAsync(Tell);
        Assert.Equal(3, partner.About(latest.Reference).Length);
        Assert.InRange(Count(), 15, 19);

        await RunForAsync(bank, clock, 4 * Second);
        Assert.Equal(30, Count());

        int Count() => old.Sum(payment => partner.About(payment.Reference).Length);
    }

    /// <summary>
    /// What a partner refuses would be refused again, so people have to look at it. Unless it says that the time was wrong: a clock can be put right, and
    /// the next try has a new time on it. And an address that is wrong in the settings can be put right too.
    /// </summary>
    [Theory]
    [InlineData(400, "not-from-this-bank", false)]
    [InlineData(400, "number-used", false)]
    [InlineData(400, null, false)]
    [InlineData(413, null, false)]
    [InlineData(400, "wrong-time", true)]
    [InlineData(404, "unknown-connection", true)]
    [InlineData(415, null, true)]
    [InlineData(302, null, true)]
    public async Task What_a_partner_refuses_is_reported_and_not_sent_again(int status, string? problem, bool comesAgain)
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "250000.01");
        await OrderAsync(client, payer.Token, payment, clock);
        partner.Answers = _ => Task.FromResult(problem is null ? Results.StatusCode(status) : PretendPartner.Problem(status, problem));

        await bank.RunAsync(Tell);
        partner.Answers = _ => Task.FromResult(Results.NoContent());
        await RunForAsync(bank, clock, 3 * Second);

        Assert.Equal(comesAgain ? 2 : 1, partner.About(payment.Reference).Length);
        var why = $"{status} {problem}".TrimEnd();
        var isReported = Log.All.Any(line =>
            line.Contains($"about payment {payment.Reference} isn't sent to partner payzo again: {why}. Somebody has to look", StringComparison.Ordinal));
        Assert.Equal(!comesAgain, isReported);
    }

    [Fact]
    public async Task After_a_week_the_gateway_gives_up_and_says_so()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "250000.01");
        await OrderAsync(client, payer.Token, payment, clock);
        partner.Answers = _ => Task.FromResult(Results.StatusCode(502));

        for (var half = 0; half < 14; half++)
        {
            await bank.RunAsync(Tell);
            clock.Advance(12 * Hour);
        }

        Assert.Equal(14, partner.About(payment.Reference).Length);
        Assert.DoesNotContain(Log.All, IsGivenUp);
        await bank.RunAsync(Tell); // a week is over
        Assert.Contains(Log.All, IsGivenUp);
        partner.Answers = _ => Task.FromResult(Results.NoContent());
        clock.Advance(12 * Hour);
        await bank.RunAsync(Tell);
        Assert.Equal(15, partner.About(payment.Reference).Length);

        // And another week later, nothing of it is left.
        Assert.Equal("1", await AskGatewayAsync($"select count(*) from gateway.news where reference = '{payment.Reference}'"));
        clock.Advance(TimeSpan.FromDays(7));
        await bank.RunAsync("ForgetAnswers");
        Assert.Equal("0", await AskGatewayAsync($"select count(*) from gateway.news where reference = '{payment.Reference}'"));

        bool IsGivenUp(string line) => line.Contains($"about payment {payment.Reference} never got to partner payzo: 502.", StringComparison.Ordinal);
    }

    /// <summary>A bank whose settings are from before goes on as it was: nobody looks, and nothing is written down.</summary>
    [Fact]
    public async Task For_a_partner_without_an_address_nothing_is_written_down()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var before = await StartAsync(partner: null, clock);
        using var client = before.NewClient(Ours);
        var payer = await LinkHereAsync();
        var payment = await ToCloudAsync(payer);
        Assert.Equal("ACCC", (await OrderAsync(client, payer.Token, payment, clock)).Status);
        await before.RunAsync(Tell);
        Assert.Equal("", await AskGatewayAsync($"select look_at from gateway.payment_orders where reference = '{payment.Reference}'"));
        Assert.Equal("0", await AskGatewayAsync($"select count(*) from gateway.news where reference = '{payment.Reference}'"));

        // Once it has one, it hears of what happens from then on.
        await using var after = await StartAsync(partner, clock);
        await after.RunAsync(Tell);
        Assert.Empty(partner.About(payment.Reference));
    }

    /// <summary>A bank can change its key while messages wait. Each try is signed with the key that is the first one then.</summary>
    [Fact]
    public async Task What_waits_while_the_bank_changes_its_key_is_signed_with_the_new_one()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        var payer = await LinkHereAsync();
        var payment = new Payment(payer.Account, await OpenAsync(), "250000.01");
        await using (var before = await StartAsync(partner, clock))
        {
            using var client = before.NewClient(Ours);
            await OrderAsync(client, payer.Token, payment, clock);
            partner.Answers = _ => Task.FromResult(Results.StatusCode(500));
            await before.RunAsync(Tell);
        }

        // Somebody has stolen the old key, so it is gone at once.
        await using var after = await StartAsync(partner, clock, settings: ("Gateway:Keys:Signing:0", KeysTests.NewEllipticCertificate()));
        clock.Advance(Second);
        partner.Answers = _ => Task.FromResult(Results.NoContent());
        await after.RunAsync(Tell);

        using var changed = after.NewClient();
        var (old, now) = (await KeysOfAsync(Bank.NewClient()), await KeysOfAsync(changed));
        Assert.NotEqual(old.ToString(), now.ToString());
        var came = partner.About(payment.Reference);
        Assert.Equal(2, came.Length);
        Jws.Open(came[0].Jwt, old);
        Jws.Open(came[1].Jwt, now);
        Assert.Equal((came[0].Number, came[0].Text), (came[1].Number, came[1].Text));

        static async Task<JsonElement> KeysOfAsync(HttpClient client) => await client.GetFromJsonAsync<JsonElement>(".well-known/jwks", Cancelled);
    }

    /// <summary>
    /// Days after the end, money comes back. The gateway doesn't look at each old payment again and again. It reads the bank's list of each day, also
    /// of those on which it wasn't running.
    /// </summary>
    [Fact]
    public async Task Money_that_comes_back_days_after_the_end_is_told_once()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock, database: "test_bank_gateway_days");
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync("test_bank_gateway_days");
        var payment = await ToCloudAsync(payer);
        await bank.RunAsync(LookThroughDays); // from now on
        await OrderAsync(client, payer.Token, payment, clock);
        await RunForAsync(bank, clock, 2 * Second);
        Assert.Equal(3, partner.About(payment.Reference).Length);

        clock.Advance(TimeSpan.FromDays(3));
        await SendBackAsync(payment, "60.00", "FOCR", clock);
        clock.Advance(1.5 * TimeSpan.FromDays(1)); // nobody was there on the day on which it came back
        for (var looks = 0; looks < 3; looks++)
        {
            await bank.RunAsync(LookThroughDays);
            await RunForAsync(bank, clock, 5 * Minute, step: Minute);
        }

        Assert.Equal(["camt.054.001.08 cloud DBIT 60.00 FOCR", "camt.054.001.08 jasmine CRDT 60.00 FOCR"], Said(partner, payment, skip: 3));
    }

    /// <summary>
    /// A bank that says for an hour only that the money has left will probably never say more, so the gateway stops looking at this one payment. If the
    /// money arrives after that, the list of the day has it.
    /// </summary>
    [Fact]
    public async Task Money_that_arrives_after_the_gateway_has_stopped_looking_is_told_once_by_the_look_at_the_day()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(partner, clock, database: "test_bank_gateway_days", settings: Controls);
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync("test_bank_gateway_days");
        var payment = await ToCloudAsync(payer);
        await SayAsync(new(SaysArrived: false));
        await bank.RunAsync(LookThroughDays);
        Assert.Equal("ACSC", (await OrderAsync(client, payer.Token, payment, clock)).Status);
        await RunForAsync(bank, clock, 66 * Minute, step: Minute);
        Assert.Equal(["camt.054.001.08 jasmine DBIT 100.00"], Said(partner, payment));
        Assert.Equal("", await Server.AskAsync($"select look_at from gateway.payment_orders where reference = '{payment.Reference}'", "test_bank_gateway_days"));

        await SayAsync(new());
        await RunForAsync(bank, clock, 10 * Second);
        Assert.Single(partner.About(payment.Reference));
        for (var looks = 0; looks < 3; looks++)
        {
            await bank.RunAsync(LookThroughDays);
            await RunForAsync(bank, clock, 5 * Minute, step: Minute);
        }

        Assert.Equal(["camt.054.001.08 cloud CRDT 100.00", "pain.002.001.10 ACCC"], Said(partner, payment, skip: 1));

        async Task SayAsync(Wish wish)
        {
            await TellBankAsync(bank, "jasmine", payer.Account, wish);
            await TellBankAsync(bank, "cloud", payment.To, wish);
        }
    }

    /// <summary>
    /// Hours later the payer's bank learns that the money has arrived. The account there is at a bank that this gateway doesn't know, so no line comes with
    /// that. The partner hears it all the same.
    /// </summary>
    [Fact]
    public async Task An_ending_that_the_bank_learns_hours_later_is_told_also_without_a_line()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, hasArrived) = (Waiting.InMinutes(0), false);
        await using var bank = await StartAsync(
            partner, clock, services => services
                .AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) => new Learns(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"), () => hasArrived))
                .AddKeyedScoped<ICoreSystem>("cloud", (provider, _) => new KnowsNothing(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "cloud"))),
            database: "test_bank_gateway_days");
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync("test_bank_gateway_days");
        var payment = await ToCloudAsync(payer);
        await bank.RunAsync(LookThroughDays);
        Assert.Equal("ACSC", (await OrderAsync(client, payer.Token, payment, clock)).Status);
        await RunForAsync(bank, clock, 3 * Hour, step: Minute);
        Assert.Equal(["camt.054.001.08 jasmine DBIT 100.00"], Said(partner, payment));

        hasArrived = true;
        for (var looks = 0; looks < 3; looks++)
        {
            await bank.RunAsync(LookThroughDays);
            await RunForAsync(bank, clock, 5 * Minute, step: Minute);
        }

        Assert.Equal(["pain.002.001.10 ACCC"], Said(partner, payment, skip: 1));
    }

    /// <summary>
    /// After an update to this version, the books are full of payments that nobody was told about. The partner has asked about all of them long ago, so it
    /// hears only of what happens from now on.
    /// </summary>
    [Fact]
    public async Task What_was_booked_before_the_gateway_began_to_speak_is_no_news()
    {
        const string database = "test_bank_gateway_before";
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        var payer = await LinkHereAsync(database);
        var payment = await ToCloudAsync(payer);
        await using (var before = await StartAsync(partner: null, clock, database: database))
        {
            using var client = before.NewClient(Ours);
            await OrderAsync(client, payer.Token, payment, clock);
        }

        clock.Advance(Minute);
        await using var after = await StartAsync(partner, clock, database: database);
        for (var looks = 0; looks < 3; looks++)
        {
            await after.RunAsync(LookThroughDays);
            await RunForAsync(after, clock, 5 * Minute, step: Minute);
        }

        Assert.Empty(partner.About(payment.Reference));

        await SendBackAsync(payment, "100.00", "AC04", clock);
        clock.Advance(5 * Minute);
        await after.RunAsync(LookThroughDays);
        await after.RunAsync(Tell);
        Assert.Contains("camt.054.001.08 jasmine CRDT 100.00 AC04", Said(partner, payment));
    }

    /// <summary>
    /// The list of one bank can't be read. That of the other one is read all the same, and nothing is lost: the next look begins where the last good one
    /// was.
    /// </summary>
    [Fact]
    public async Task What_happened_while_the_list_of_a_day_could_not_be_read_is_told_later()
    {
        await using var partner = await PretendPartner.StartAsync();
        var (clock, isBroken) = (Waiting.InMinutes(0), false);
        await using var bank = await StartAsync(
            partner, clock, services => services.AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) =>
                new Breaks(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"), () => isBroken)),
            database: "test_bank_gateway_days");
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync("test_bank_gateway_days");
        var (inside, toCloud) = (new Payment(payer.Account, await OpenAsync(), "100.00"), await ToCloudAsync(payer));
        await bank.RunAsync(LookThroughDays);
        foreach (var payment in (Payment[])[inside, toCloud])
        {
            await OrderAsync(client, payer.Token, payment, clock);
        }

        await RunForAsync(bank, clock, 2 * Second);
        foreach (var payment in (Payment[])[inside, toCloud])
        {
            await SendBackAsync(payment, "100.00", "AC04", clock);
        }

        isBroken = true;
        clock.Advance(5 * Minute);
        await bank.RunAsync(LookThroughDays);
        await bank.RunAsync(Tell);
        Assert.Contains(Log.All, line => line.Contains("couldn't look through the days of jasmine", StringComparison.Ordinal));
        Assert.Contains("camt.054.001.08 cloud DBIT 100.00 AC04", Said(partner, toCloud));
        Assert.Empty(Said(partner, inside, skip: 3));

        isBroken = false;
        clock.Advance(TimeSpan.FromDays(3));
        await bank.RunAsync(LookThroughDays);
        await bank.RunAsync(Tell);
        Assert.Equal(["camt.054.001.08 jasmine CRDT 100.00 AC04", "camt.054.001.08 jasmine DBIT 100.00 AC04"], Said(partner, inside, skip: 3));
    }

    /// <summary>After some days on which the gateway wasn't there it has many lists to read. A bank has its minute for each, and not for all together.</summary>
    [Fact]
    public async Task A_bank_that_needs_long_for_each_list_is_read_to_the_end()
    {
        await using var partner = await PretendPartner.StartAsync();
        var clock = Waiting.InMinutes(0);
        await using var bank = await StartAsync(
            partner, clock, services => services.AddKeyedScoped<ICoreSystem>("jasmine", (provider, _) =>
                new TakesLong(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"), clock)),
            database: "test_bank_gateway_days");
        using var client = bank.NewClient(Ours);
        var payer = await LinkHereAsync("test_bank_gateway_days");
        var payment = new Payment(payer.Account, await OpenAsync(), "100.00");
        await bank.RunAsync(LookThroughDays);
        await OrderAsync(client, payer.Token, payment, clock);
        await RunForAsync(bank, clock, 2 * Second);
        Assert.Equal(3, partner.About(payment.Reference).Length);

        clock.Advance(TimeSpan.FromDays(3));
        await SendBackAsync(payment, "100.00", "AC04", clock);
        clock.Advance(5 * Minute);
        await bank.RunAsync(LookThroughDays);
        await bank.RunAsync(Tell);

        Assert.Equal(["camt.054.001.08 jasmine CRDT 100.00 AC04", "camt.054.001.08 jasmine DBIT 100.00 AC04"], Said(partner, payment, skip: 3));
        Assert.DoesNotContain(Log.All, line => line.Contains("couldn't look through the days", StringComparison.Ordinal));
    }

    private static (string, string)[] Controls => [("TestBank:ControlsPort", $"{TestBankServer.FreePort()}")];

    /// <summary>A copy of the gateway. With a clock of its own it does by itself nothing that the test doesn't want.</summary>
    /// <param name="partner">Where it brings its messages. Null for settings from before.</param>
    private async Task<TestBankServer> StartAsync(
        PretendPartner? partner, TimeProvider? clock, Action<IServiceCollection>? services = null, string database = Database, params (string Name, string Value)[] settings)
    {
        Bank = await Server.BankOfItsOwnAsync(database);
        return Bank.Another(
            clock,
            own =>
            {
                own.AddSingleton<ILoggerProvider>(Log);
                services?.Invoke(own);
            },
            [Bank.ItsName, .. partner is null ? Array.Empty<(string, string)>() : [("Gateway:Partners:0:MessagesAddress", partner.Address)], .. settings]);
    }

    /// <summary>
    /// Somebody who links an account at this gateway. The bank's page knows only the real time. Every test begins with this. What an earlier one has left
    /// waiting is gone then, or it would go out first.
    /// </summary>
    private async Task<LinkedPayer> LinkHereAsync(string database = Database)
    {
        await Server.FirstPayment;
        Bank = await Server.BankOfItsOwnAsync(database);
        await Server.AskAsync("delete from gateway.news; delete from gateway.day_looks; update gateway.payment_orders set look_at = null where look_at is not null", database);
        using var client = Bank.NewClient(Ours);
        return await LinkAsync(client);
    }

    private async Task<Payment> ToCloudAsync(LinkedPayer payer, string amount = "100.00") => new(payer.Account, await OpenAsync("cloud"), amount, ToBank: "cloud");

    /// <summary>The recipient's bank sends money back now that had arrived.</summary>
    private Task<string> SendBackAsync(Payment payment, string amount, string reason, TimeProvider clock) => Server.AskAsync(
        $"insert into core.returns values (gen_random_uuid(), gen_random_uuid(), 'jasmine', 'payzo', '{payment.Reference}', {amount}, '{reason}', true, '{clock.GetUtcNow():O}')", "test_bank_core");

    /// <summary>The order waits in the core system, and the partner has given up on it.</summary>
    private async Task<WaitingOrder> OrderAndHangUpAsync(HttpClient client, SlowCore core, LinkedPayer payer, Payment payment, TimeProvider clock)
    {
        using var hangsUp = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        var ordering = OrderAsync(client, payer.Token, payment, clock, cancellationToken: hangsUp.Token);
        var order = await core.ArrivesAsync();
        await hangsUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ordering);
        await order.IsLeftAsync();
        return order;
    }

    /// <summary>Lets time pass, and lets the gateway look as often as this.</summary>
    private static async Task RunForAsync(TestBankServer bank, FakeTimeProvider clock, TimeSpan time, TimeSpan? step = null)
    {
        for (var passed = TimeSpan.Zero; passed < time; passed += step ?? Second)
        {
            clock.Advance(step ?? Second);
            await bank.RunAsync(Tell);
        }
    }

    /// <summary>In the order of the alphabet, because messages that wait together go out together.</summary>
    /// <param name="skip">How many came before those that the test is about.</param>
    private static string[] Said(PretendPartner partner, Payment payment, int skip = 0) =>
        [.. partner.About(payment.Reference).Skip(skip).Select(one => one.Says).Order(StringComparer.Ordinal)];

    private Task<string> AskGatewayAsync(string sql) => Server.AskAsync(sql, Database);

    private static async Task TellBankAsync(TestBankServer bank, string name, string account, Wish wish)
    {
        await using var scope = bank.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<TestControls>().TellAsync(name, account, wish, Cancelled));
    }

    /// <summary>Knows a payment, and has nothing in its books yet.</summary>
    private sealed class Hides(ICoreSystem right, Func<bool> isHidden) : OtherCoreSystem(right)
    {
        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            isHidden() ? null : await base.FindBookingAsync(partner, reference, cancellationToken);
    }

    /// <summary>Cannot say what was booked on a day.</summary>
    private sealed class Breaks(ICoreSystem right, Func<bool> isBroken) : OtherCoreSystem(right)
    {
        public override Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken) =>
            isBroken() ? throw new InvalidOperationException("The list is too long.") : base.ListDayAsync(day, cancellationToken);
    }

    /// <summary>Needs 40 seconds for the list of a day.</summary>
    private sealed class TakesLong(ICoreSystem right, FakeTimeProvider clock) : OtherCoreSystem(right)
    {
        public override Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken)
        {
            clock.Advance(40 * Second);
            return base.ListDayAsync(day, cancellationToken);
        }
    }

    /// <summary>The payer's bank. That the money has arrived, it learns only when the test says so.</summary>
    private sealed class Learns(ICoreSystem right, Func<bool> hasArrived) : OtherCoreSystem(right)
    {
        public override async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
        {
            var answer = await base.BookAsync(order, cancellationToken);
            return answer with { Booking = AsKnown(answer.Booking) };
        }

        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            AsKnown(await base.FindBookingAsync(partner, reference, cancellationToken));

        public override async Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken) =>
            [.. (await base.ListDayAsync(day, cancellationToken)).Select(booking => AsKnown(booking)!)];

        private Booking? AsKnown(Booking? booking) => booking is null ? null : booking with { HasArrived = hasArrived() };
    }

    /// <summary>Stands for a bank that isn't at this gateway.</summary>
    private sealed class KnowsNothing(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) => Task.FromResult<Booking?>(null);

        public override Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Booking>>([]);
    }

    /// <summary>Answers no question about a payment while the switch is on.</summary>
    private sealed class Hangs(ICoreSystem right, Hangs.Switch hangs) : OtherCoreSystem(right)
    {
        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken)
        {
            if (hangs.IsOn)
            {
                Interlocked.Increment(ref hangs.Asking);
                await hangs.IsOver.Task.WaitAsync(cancellationToken);
            }

            return await base.FindBookingAsync(partner, reference, cancellationToken);
        }

        public sealed class Switch
        {
            /// <summary>How many have asked since then.</summary>
            public int Asking;

            public bool IsOn { get; set; }

            public TaskCompletionSource IsOver { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <param name="RetryAfter">In seconds, or as a date.</param>
    private sealed record Later(int Status, string RetryAfter) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            (httpContext.Response.StatusCode, httpContext.Response.Headers.RetryAfter) = (Status, RetryAfter);
            return Task.CompletedTask;
        }
    }
}
