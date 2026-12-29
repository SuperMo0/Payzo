using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BankGateway.CoreSystem;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// What Payzo hears from a bank about a payment. No endpoint pays yet, so these tests call the connection itself. The bank
/// behind it is the real test bank.
/// </summary>
public sealed class PaymentConnectionTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_that_is_sent_twice_arrives_once_and_both_banks_say_so()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("cloud"));
        var payment = Pay(payer, recipient, 125_050);

        await SendAsync(payer, payment);
        await SendAsync(payer, payment);

        var here = await AskAsync(payment, PaymentSide.Payer);
        Assert.Equal((true, BankSays.Arrived, "ACCC"), (here.IsKnown, here.Says, here.Code));
        Assert.Equal(-125_050, Assert.Single(here.Lines).Amount);
        var there = await AskAsync(payment, PaymentSide.Recipient);
        Assert.Equal((true, BankSays.NotDone, null), (there.IsKnown, there.Says, there.Code));
        Assert.Equal(125_050, Assert.Single(there.Lines).Amount);
        Assert.NotEqual(here.Lines[0].Reference, there.Lines[0].Reference);
        Assert.Equal(here.Lines, (await AskAsync(payment, PaymentSide.Payer)).Lines);
        Assert.Equal((24_874_950, 25_125_050), (await BalanceAsync(payer), await BalanceAsync(recipient)));
    }

    [Fact]
    public async Task A_payment_that_never_got_there_is_not_known_and_a_refused_one_says_why()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));

        var never = await AskAsync(Pay(payer, recipient, 100), PaymentSide.Payer);
        Assert.Equal((false, BankSays.NotDone), (never.IsKnown, never.Says));

        var tooMuch = Pay(payer, recipient, 25_000_001);
        await SendAsync(payer, tooMuch); // the bank has it, and more isn't said here
        var refused = await AskAsync(tooMuch, PaymentSide.Payer);
        Assert.Equal((true, BankSays.Refused, WhyRefused.NotEnoughMoney, "RJCT AM04"), (refused.IsKnown, refused.Says, refused.Why, refused.Code));
        Assert.Empty(refused.Lines);
        Assert.Equal(25_000_000, await BalanceAsync(payer));
    }

    /// <summary>The person took their permission back while the payment was on its way. The money may have moved all the same.</summary>
    [Fact]
    public async Task Payzo_can_still_ask_after_the_link_has_ended_and_send_no_more()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        await SendAsync(payer, payment);
        await server.AskAsync($"delete from core.links where account_number = '{payer.Account.Number}'", "test_bank_core");

        Assert.Equal(BankSays.Arrived, (await AskAsync(payment, PaymentSide.Payer)).Says);
        // The bank says 403. So could anything in between, so it counts for nothing more than "we don't know".
        var error = await Assert.ThrowsAsync<BankConnectionException>(() => SendAsync(payer, Pay(payer, recipient, 100)));
        Assert.Equal(BankProblem.Unclear, error.Problem);
    }

    /// <summary>
    /// Here each bank has a connection of its own, as if they had nothing to do with each other. The first one says that the
    /// money is in the other account. It can't know that, so it counts for less, and the other bank has to say it.
    /// </summary>
    [Fact]
    public async Task What_a_bank_says_about_another_banks_account_is_not_believed()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("cloud"));
        var payment = Pay(payer, recipient, 125_050);
        await SendAsync(payer, payment);
        await using var apart = server.Start(settings:
        [
            .. from setting in server.Bank.Settings
               where setting.Name.StartsWith("Banks:Gateways:0:", StringComparison.Ordinal) && !setting.Name.Contains(":Banks:1:", StringComparison.Ordinal)
               select (setting.Name.Replace("Gateways:0:", "Gateways:1:", StringComparison.Ordinal), setting.Value),
            ("Banks:Gateways:0:Banks:1:Id", "elsewhere"),
            ("Banks:Gateways:1:Id", "another-connection"),
            ("Banks:Gateways:1:Banks:0:Id", "cloud"),
        ]);

        var here = await AskAsync(payment, PaymentSide.Payer, apart);
        var there = await AskAsync(payment, PaymentSide.Recipient, apart);

        Assert.Equal((BankSays.Settled, "ACCC", -125_050), (here.Says, here.Code, Assert.Single(here.Lines).Amount));
        Assert.Equal(125_050, Assert.Single(there.Lines).Amount);
    }

    /// <summary>
    /// Whatever stands between Payzo and the bank can answer in its name, and the bank itself can fail after the money has
    /// moved. So none of these is a refusal. 408 comes from something on the way when the bank takes too long.
    /// </summary>
    [Fact]
    public async Task No_status_of_HTTP_is_a_refusal()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var status = 0;
        await using var copy = server.StartWith(services =>
            services.AddHttpClient(GatewayConnection.HttpClientFor("test-banks")).AddHttpMessageHandler(() => new InBetween(() => status)));
        (int Status, BankProblem Problem)[] tried =
        [
            (200, BankProblem.Unclear), (204, BankProblem.Unclear), (302, BankProblem.Unclear),
            (400, BankProblem.Unclear), (401, BankProblem.Unclear), (403, BankProblem.Unclear), (404, BankProblem.Unclear), (408, BankProblem.NoAnswer),
            (409, BankProblem.Unclear), (422, BankProblem.Unclear), (429, BankProblem.NoAnswer),
            (500, BankProblem.NoAnswer), (502, BankProblem.NoAnswer), (503, BankProblem.NoAnswer), (504, BankProblem.NoAnswer),
        ];
        foreach (var one in tried)
        {
            status = one.Status;
            var payment = Pay(payer, recipient, 100);

            Assert.Equal(one, (status, (await Assert.ThrowsAsync<BankConnectionException>(() => SendAsync(payer, payment, copy))).Problem));
            Assert.Equal(one, (status, (await Assert.ThrowsAsync<BankConnectionException>(() => AskAsync(payment, PaymentSide.Payer, copy))).Problem));

            // The bank had it before the answer was lost, and the money has moved.
            Assert.Equal(BankSays.Arrived, (await AskAsync(payment, PaymentSide.Payer)).Says);
        }

        Assert.Equal(25_000_000 - (100 * tried.Length), await BalanceAsync(payer));
    }

    /// <summary>An answer is worth nothing for another question, even if both are about the same payment.</summary>
    [Fact]
    public async Task An_answer_to_an_earlier_question_does_not_count()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        var recorder = new Recorder();
        await using var copy = server.StartWith(services => services.AddHttpClient(GatewayConnection.HttpClientFor("test-banks")).AddHttpMessageHandler(() => new Replaying(recorder)));

        Assert.False((await AskAsync(payment, PaymentSide.Payer, copy)).IsKnown);
        await SendAsync(payer, payment);

        var error = await Assert.ThrowsAsync<BankConnectionException>(() => AskAsync(payment, PaymentSide.Payer, copy));
        Assert.Equal(BankProblem.Unclear, error.Problem);
    }

    [Fact]
    public async Task An_answer_that_is_not_about_this_payment_is_reported_as_that()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        await SendAsync(payer, payment);

        // The bank knows it with another amount and another recipient than we do.
        foreach (var ours in (PaymentOrder[])[payment with { Amount = 101 }, payment with { To = new("jasmine", payer.Account.Number) }])
        {
            var error = await Assert.ThrowsAsync<BankConnectionException>(() => AskAsync(ours, PaymentSide.Payer));
            Assert.Equal(BankProblem.DoesNotFit, error.Problem);
            Assert.DoesNotContain(payer.Account.Number, error.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// How everybody outside of this module reaches a bank: they name the payment and the account, and the module finds the
    /// bank and the permission. So nobody can send a payment to another bank, or with a permission for another account.
    /// </summary>
    [Fact]
    public async Task A_payment_finds_its_bank_and_its_permission_by_itself()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("cloud"));
        var payment = Pay(payer, recipient, 125_050);

        Assert.Equal(SendOutcome.Taken, await WithBanksAsync(payer, banks => banks.SendAsync(payment, payer.Account.Id, Yes, Cancelled)));

        // To ask, nobody has to be anybody.
        var (here, there) = (await WithBanksAsync(recipient, banks => banks.AskAsync(payment, PaymentSide.Payer, Cancelled)), await WithBanksAsync(recipient, banks => banks.AskAsync(payment, PaymentSide.Recipient, Cancelled)));
        Assert.Equal((BankSays.Arrived, -125_050, false), (here.Answer!.Says, Assert.Single(here.Answer.Lines).Amount, here.DoesNotFit));
        Assert.Equal(125_050, Assert.Single(there.Answer!.Lines).Amount);
        Assert.True((await WithBanksAsync(payer, banks => banks.AskAsync(payment with { Amount = 1 }, PaymentSide.Payer, Cancelled))).DoesNotFit);
    }

    [Fact]
    public async Task Nothing_is_sent_from_an_account_that_is_not_the_payers_or_not_that_of_the_payment()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        var sent = 0;
        await using var copy = server.StartWith(services =>
            services.AddHttpClient(GatewayConnection.HttpClientFor("test-banks")).AddHttpMessageHandler(() => new Counting(() => Interlocked.Increment(ref sent))));

        Assert.Equal(SendOutcome.NoPermission, await SendAsync(recipient, payment, payer)); // somebody else's
        Assert.Equal(SendOutcome.NoPermission, await SendAsync(payer, payment, recipient));
        Assert.Equal(SendOutcome.NoPermission, await SendAsync(payer, payment with { From = payment.To }, payer));
        Assert.Equal(SendOutcome.NoPermission, await SendAsync(payer, payment with { From = payment.From with { Bank = "cloud" } }, payer));
        Assert.Equal(SendOutcome.HeldBack, await SendAsync(payer, payment, payer, goesOut: false));

        // The bank would notice too. But it doesn't even hear of it.
        Assert.Equal(0, sent);
        Assert.Equal(SendOutcome.Taken, await SendAsync(payer, payment, payer));
        Assert.Equal(1, sent);

        Task<SendOutcome> SendAsync(Customer customer, PaymentOrder order, Customer owner, bool goesOut = true) =>
            WithBanksAsync(customer, banks => banks.SendAsync(order, owner.Account.Id, _ => Task.FromResult(goesOut), Cancelled), copy);
    }

    /// <summary>A bank that is silent is no error for whoever takes care of a payment. It only means that we don't know.</summary>
    [Fact]
    public async Task A_silent_bank_gives_no_answer_and_no_exception()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        await using var copy = server.Start(settings: [("Banks:Gateways:0:ServerAddress", "https://127.0.0.1:1/"), ("Banks:Patience", "00:00:02")]);

        Assert.Equal(SendOutcome.Unclear, await WithBanksAsync(payer, banks => banks.SendAsync(payment, payer.Account.Id, Yes, Cancelled), copy));
        Assert.Equal(default, await WithBanksAsync(payer, banks => banks.AskAsync(payment, PaymentSide.Payer, Cancelled), copy));
        // One that isn't in the settings any more is as silent as that.
        Assert.Equal(default, await WithBanksAsync(payer, banks => banks.AskAsync(payment with { From = new("gone", "1") }, PaymentSide.Payer, Cancelled), copy));

        // But whoever stops the server doesn't wait for a bank.
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WithBanksAsync(payer, banks => banks.AskAsync(payment, PaymentSide.Payer, stop.Token), copy));
    }

    [Theory]
    [InlineData("Times:UnknownCountsAfter", "00:10:00")] // the last instruction can still arrive, so it would be called refused too early
    [InlineData("Times:UnknownCountsAfter", "00:00:30")]
    [InlineData("Times:SendFor", "00:10:00")]
    [InlineData("Times:UnknownCountsAfter", "nonsense")]
    [InlineData("Times:UnknownCountsAfterwards", "00:20:00")] // no such name
    [InlineData("Banks:0:Id", "Jasmine Bank")]
    [InlineData("Banks:0:Id", "bank/jasmine")]
    [InlineData("Banks:0:Id", "bank-100000000001")]
    public async Task The_server_does_not_start_with_times_or_banks_that_would_make_the_books_wrong(string setting, string value)
    {
        var printed = await server.RefusesToStartAsync(($"Banks:Gateways:0:{setting}", value));

        Assert.Contains(setting.Contains("Times", StringComparison.Ordinal) ? "UnknownCountsAfter" : "needs an Id of small letters", printed, StringComparison.Ordinal);
    }

    /// <summary>Whoever looks at the log later sees which of the two kinds of token opened the bank's door.</summary>
    [Fact]
    public async Task The_log_says_with_whose_token_a_bank_was_asked()
    {
        var lines = new LogLines();
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100);
        await using var copy = server.StartWith(services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(lines), settings: ("Logging:LogLevel:Payzo", "Information"));

        await SendAsync(payer, payment, copy);
        await AskAsync(payment, PaymentSide.Payer, copy);

        Assert.Contains($"Payment {payment.Id} goes to jasmine, with the token of the payer.", lines.All);
        Assert.Contains($"jasmine is asked about payment {payment.Id}, with Payzo's own token.", lines.All);
        Assert.DoesNotContain(lines.All, line => line.Contains(payer.Account.Number, StringComparison.Ordinal) || line.Contains($"{payment.Uetr}", StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether it went out makes all the difference. If the bank gives no permission any more, nothing has. If it says 403 to the
    /// order itself, it may have been carried out, because anybody on the way can say that.
    /// </summary>
    [Fact]
    public async Task Without_a_permission_nothing_goes_out_and_after_a_403_it_may_have()
    {
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var (hasGoneOut, payment) = (false, Pay(payer, recipient, 100));
        await using (var copy = server.StartWith(services => services.AddHttpClient(GatewayConnection.HttpClientFor("test-banks")).AddHttpMessageHandler(() => new InBetween(() => 403))))
        {
            Assert.Equal(SendOutcome.Forbidden, await SendAsync(copy));
            Assert.True(hasGoneOut);
        }

        Assert.Equal(BankSays.Arrived, (await AskAsync(payment, PaymentSide.Payer)).Says);

        // Now the other one, whose permission has ended. Payzo can't even get a token for it.
        await using (var scope = server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(recipient.Id))
        {
            var account = (await scope.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(Cancelled))[0];
            await scope.ServiceProvider.GetRequiredService<BankConnections>().Find(account.Bank.Id)!.Value.Connection.GiveBackAsync(account.Access, Cancelled);
        }

        hasGoneOut = false;
        payment = Pay(recipient, payer, 100);
        Assert.Equal(SendOutcome.NoPermission, await WithBanksAsync(recipient, banks => banks.SendAsync(payment, recipient.Account.Id, GoesOut, Cancelled)));
        Assert.False(hasGoneOut);

        Task<bool> GoesOut(CancellationToken cancellationToken) => Task.FromResult(hasGoneOut = true);

        Task<SendOutcome> SendAsync(PayzoServer.RunningServer copy) => WithBanksAsync(payer, banks => banks.SendAsync(payment, payer.Account.Id, GoesOut, Cancelled), copy);
    }

    /// <summary>
    /// The server looks at the clock, and then its machine stands still for some minutes, right before the instruction goes out.
    /// By now, somebody else may have believed "I don't know it". So the instruction must not begin to count from now.
    /// </summary>
    /// <param name="minutes">How long it stands still.</param>
    /// <param name="countsUntil">How many minutes after the approval the instruction runs out. Null if it isn't sent any more.</param>
    [Theory]
    [InlineData(0, 5)]
    [InlineData(4, 9)]
    [InlineData(9, 10)]
    [InlineData(10, null)]
    public async Task An_instruction_that_goes_out_late_does_not_count_for_longer(int minutes, int? countsUntil)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var bank = server.Bank.Another(clock, settings: server.Bank.ItsName);
        long? until = null;
        await using var copy = server.StartWith(
            services => services.AddHttpClient(GatewayConnection.HttpClientFor("test-banks")).AddHttpMessageHandler(() => new Reading(seen => until = seen)),
            clock, ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri));
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 100) with { ApprovedAt = clock.GetUtcNow() };

        await WithBanksAsync(payer, banks => banks.SendAsync(payment, payer.Account.Id, StandsStill, Cancelled), copy);

        Assert.Equal(countsUntil is { } most ? payment.ApprovedAt.AddMinutes(most).ToUnixTimeSeconds() : null, until);

        Task<bool> StandsStill(CancellationToken cancellationToken)
        {
            clock.Advance(TimeSpan.FromMinutes(minutes));
            return Task.FromResult(true);
        }
    }

    /// <summary>
    /// Every answer about a payment is kept, so a bank can't send one of any size. There is room for fifteen times in which a part of the money
    /// came back, and not for fifty.
    /// </summary>
    [Theory]
    [InlineData(15, true)]
    [InlineData(50, false)]
    public async Task An_answer_is_read_only_up_to_a_size_in_which_every_real_one_has_room(int timesBack, bool isRead)
    {
        await using var bank = server.Bank.Another(
            services: ofBank => ofBank.AddKeyedScoped<ICoreSystem>(
                "jasmine", (provider, _) => new GivesBackOften(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, "jasmine"), timesBack)),
            settings: server.Bank.ItsName);
        await using var copy = server.Start(settings: ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri));
        var (payer, recipient) = (await NewCustomerAsync("jasmine"), await NewCustomerAsync("jasmine"));
        var payment = Pay(payer, recipient, 10_000);
        await SendAsync(payer, payment, copy);

        if (isRead)
        {
            Assert.Equal(1 + timesBack, (await AskAsync(payment, PaymentSide.Payer, copy)).Lines.Count);
        }
        else
        {
            var error = await Assert.ThrowsAsync<BankConnectionException>(() => AskAsync(payment, PaymentSide.Payer, copy));
            Assert.Contains("more than", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(isRead ? "1" : "0", await server.AskAsync($"select count(*) from banks.kept_messages where payment_id = '{payment.Id}' and kind = 'payment-answer'"));
    }

    private static Task<bool> Yes(CancellationToken cancellationToken) => Task.FromResult(true);

    private sealed record Customer(Guid Id, PaymentAccount Account);

    private static PaymentOrder Pay(Customer from, Customer to, long amount) => new(
        Guid.CreateVersion7(), Guid.NewGuid(), new(from.Account.Bank, from.Account.Number), new(to.Account.Bank, to.Account.Number), amount, Fee: 0, ApprovedWith.Pin,
        DateTimeOffset.UtcNow, Signed: null);

    private async Task<Customer> NewCustomerAsync(string bank)
    {
        var browser = new Browser(server.Http);
        var id = await server.IdOfAsync(await browser.SignUpWithNewNumberAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank, bank)).Status);
        await using var scope = server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(id);
        return new(id, (await scope.ServiceProvider.GetRequiredService<IPaymentAccounts>().FindReceivingAsync(id, Cancelled))!);
    }

    private async Task<T> WithBanksAsync<T>(Customer customer, Func<IBankPayments, Task<T>> run, PayzoServer.RunningServer? copy = null)
    {
        await using var scope = (copy?.Services ?? server.Services).GetRequiredService<IServiceScopeFactory>().CreateScopeFor(customer.Id);
        return await run(scope.ServiceProvider.GetRequiredService<IBankPayments>());
    }

    private async Task SendAsync(Customer payer, PaymentOrder payment, PayzoServer.RunningServer? copy = null)
    {
        await using var scope = (copy?.Services ?? server.Services).GetRequiredService<IServiceScopeFactory>().CreateScopeFor(payer.Id);
        var account = (await scope.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(Cancelled))[0];
        await scope.ServiceProvider.GetRequiredService<BankConnections>().Find(account.Bank.Id)!.Value.Connection.SendPaymentAsync(payment, account.Access, Yes, Cancelled);
    }

    private async Task<PaymentAtBank> AskAsync(PaymentOrder payment, PaymentSide side, PayzoServer.RunningServer? copy = null)
    {
        await using var scope = (copy?.Services ?? server.Services).CreateAsyncScope();
        var bank = side == PaymentSide.Payer ? payment.From.Bank : payment.To.Bank;
        var reply = await scope.ServiceProvider.GetRequiredService<BankConnections>().Find(bank)!.Value.Connection.AskPaymentAsync(payment, side, Cancelled);
        Assert.NotNull(reply.Answer);
        return reply.Answer;
    }

    /// <summary>In hundredths, by the bank's own books.</summary>
    private async Task<long> BalanceAsync(Customer customer)
    {
        var link = await server.Bank.AtTheCounterAsync(counter => counter.LinkAsync(customer.Account.Bank, customer.Account.Number, Cancelled));
        return (long)((await server.Bank.AskCoreAsync(core => core.ReadBalanceAsync(link, Cancelled), customer.Account.Bank))!.Amount * 100);
    }

    /// <summary>A core system that has a line for every time in which one lira of a payment came back.</summary>
    private sealed class GivesBackOften(ICoreSystem right, int times) : OtherCoreSystem(right)
    {
        public override async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
            await base.FindBookingAsync(partner, reference, cancellationToken) is not { } booking ? null
                : booking with { Returns = [.. Enumerable.Range(0, times).Select(_ => new BookedReturn($"{Guid.NewGuid():N}", $"{Guid.NewGuid():N}", 1.00m, "AC04", booking.BookedAt))] };
    }

    /// <summary>Reads until when an order counts.</summary>
    private sealed class Reading(Action<long> seen) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/payments")
            {
                var jwt = await request.Content!.ReadAsStringAsync(cancellationToken);
                seen(JsonElement.Parse(Base64Url.DecodeFromChars(jwt.Split('.')[1])).GetProperty("exp").GetInt64());
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Counts the orders that go out to a bank.</summary>
    private sealed class Counting(Action seen) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/payments")
            {
                seen();
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>Lets the request through to the bank, and then answers in its place.</summary>
    private sealed class InBetween(Func<int> status) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = await base.SendAsync(request, cancellationToken);
            if (!request.RequestUri!.AbsolutePath.StartsWith("/payment", StringComparison.Ordinal))
            {
                return answer;
            }

            answer.Dispose();
            return new((HttpStatusCode)status()) { Content = new StringContent("The connection is ready. RJCT", Encoding.UTF8, new MediaTypeHeaderValue("text/html")), RequestMessage = request };
        }
    }

    private sealed class Recorder
    {
        public string? First { get; set; }
    }

    /// <summary>Gives the first answer about a payment again and again. It is really from the bank, and not a minute old.</summary>
    private sealed class Replaying(Recorder recorder) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri!.AbsolutePath != "/payment-status")
            {
                return answer;
            }

            recorder.First ??= await answer.Content.ReadAsStringAsync(cancellationToken);
            answer.Content = new StringContent(recorder.First, new MediaTypeHeaderValue("application/jwt"));
            return answer;
        }
    }
}
