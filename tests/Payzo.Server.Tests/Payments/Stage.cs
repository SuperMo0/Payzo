using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Xml.Linq;
using BankGateway.CoreSystem;
using BankMessages;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Banks.Connections.Gateway;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Paying;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Tests.Banks;
using TestBank.Controls;
using TestBank.Core;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// A Payzo and a bank for a test that wants to decide what happens when. Both have the same clock, which only the test moves.
/// Nobody takes care of payments by himself: <see cref="TurnAsync"/> does it once, so a test never waits or guesses. And
/// whatever goes from Payzo to the bank passes through the hands of the test.
/// </summary>
internal sealed class Stage : IAsyncDisposable
{
    private readonly PayzoServer _all;
    private readonly TestBankServer _bank;
    private readonly PayzoServer.RunningServer _payzo;
    private readonly StartPayzo _start;
    private readonly bool _isAgain;
    private readonly string _database;

    private Stage(PayzoServer all, StageClock clock, TestBankServer bank, Messenger messenger, StartPayzo start, BanksInBetween? banks, (string, string)[] settings, bool isAgain, string database)
    {
        (_all, Clock, _bank, Messenger, _start, _isAgain, _database) = (all, clock, bank, messenger, start, isAgain, database);
        _payzo = start(banks, settings);
    }

    private delegate PayzoServer.RunningServer StartPayzo(BanksInBetween? banks, (string Name, string Value)[] settings);

    public StageClock Clock { get; }

    public Messenger Messenger { get; }

    public LogLines Log { get; private init; } = new();

    private ConcurrentQueue<Said> Told { get; init; } = new();

    /// <summary>The bank whose copy this one is. People see its pages, which know only the real time.</summary>
    private TestBankServer? Home { get; init; }

    public HttpClient Http => _payzo.Http;

    public TestBankServer Bank => _bank;

    public IServiceProvider Services => _payzo.Services;

    /// <param name="core">Takes the place of the bank's own system.</param>
    /// <param name="slow">The same, for one that works only when the test says so.</param>
    /// <param name="banks">Stands between Payzo's carrier and the banks.</param>
    /// <param name="breaksAfter">
    /// The messenger stands behind the circuit breaker, and that stops everything after so many failures. Otherwise it stands
    /// before it.
    /// </param>
    /// <param name="versions">What is under the seals, for a Payzo of another release.</param>
    /// <param name="services">Changes something else in Payzo.</param>
    /// <param name="controls">Whether the bank can be told to be difficult (<see cref="TellBankAsync"/>).</param>
    /// <param name="apart">
    /// Whether each bank has a connection of its own, as if they had nothing to do with each other. The second one, for the bank
    /// <c>cloud</c>, is <c>Banks:Gateways:1</c>. Otherwise both are behind one gateway, which hears from both.
    /// </param>
    /// <param name="database">One from <see cref="PayzoServer.NewDatabaseAsync"/>, for a test that breaks something in it. Otherwise all stages share one.</param>
    /// <param name="speaks">
    /// A bank from <see cref="PayzoServer.BankOfItsOwnAsync"/> that tells this Payzo by itself what happens to its payments, whenever the test says
    /// <see cref="SpeakAsync"/>.
    /// </param>
    public static Stage Build(
        PayzoServer all, Func<ICoreSystem, ICoreSystem>? core = null, SlowCore? slow = null, BanksInBetween? banks = null, int? breaksAfter = null, SealVersions? versions = null,
        Action<IServiceCollection>? services = null, bool controls = false, bool apart = false, (string Name, string Value)? database = null, TestBankServer? speaks = null,
        params (string Name, string Value)[] settings)
    {
        var (now, home) = (DateTimeOffset.UtcNow, speaks ?? all.Bank);
        Uri? payzo = null;
        var told = new ConcurrentQueue<Said>();
        // On a whole second, so that a test can say exactly when something has to happen.
        var (clock, messenger, log) = (new StageClock(now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond))), new Messenger { BankKey = BankKeyOf(all) }, new LogLines());
        var bank = home.Another(
            clock,
            ofBank =>
            {
                slow?.Replace(ofBank);
                foreach (var name in core is null ? Array.Empty<string>() : ["jasmine", "cloud"])
                {
                    ofBank.AddKeyedScoped<ICoreSystem>(name, (provider, _) => core!(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, name)));
                }

                // The bank starts before Payzo, and its settings have to name an address by then.
                ofBank.PostConfigure<HttpClientFactoryOptions>(BankGateway.GatewayExtensions.MessagesClient, options => options.HttpMessageHandlerBuilderActions.Add(
                    builder => builder.AdditionalHandlers.Add(new ToPayzo(() => payzo!, told))));
            },
            [
                home.ItsName,
                .. controls ? [("TestBank:ControlsPort", $"{TestBankServer.FreePort()}")] : Array.Empty<(string, string)>(),
                .. speaks is null ? Array.Empty<(string, string)>() : [("Gateway:Partners:0:MessagesAddress", "http://payzo.example/api/v1/bank-messages/test-banks")],
            ]);
        (string, string)[] second = !apart ? [] :
        [
            .. from setting in all.Bank.Settings
               where setting.Name.StartsWith("Banks:Gateways:0:", StringComparison.Ordinal) && !setting.Name.Contains(":Banks:1:", StringComparison.Ordinal)
               select (setting.Name.Replace("Gateways:0:", "Gateways:1:", StringComparison.Ordinal), setting.Value),
            ("Banks:Gateways:0:Banks:1:Id", "elsewhere"),
            ("Banks:Gateways:1:Id", TestBankServer.AnotherConnection),
            ("Banks:Gateways:1:Banks:0:Id", "cloud"),
            ("Banks:Gateways:1:ServerAddress", bank.Address.AbsoluteUri),
        ];
        var name = new NpgsqlConnectionStringBuilder((database ?? all.QuietDatabase).Value).Database!;
        var stage = new Stage(all, clock, bank, messenger, Start, banks, settings, isAgain: false, name) { Log = log, Told = told, Home = home };
        payzo = stage.Http.BaseAddress;
        return stage;

        PayzoServer.RunningServer Start(BanksInBetween? between, (string, string)[] own) => all.StartWith(
            ofPayzo =>
            {
                Listen(ofPayzo, messenger, breaksAfter);
                if (between is not null)
                {
                    ofPayzo.AddScoped<IBankPayments>(provider => between.Around(ActivatorUtilities.CreateInstance<BankPayments>(provider)));
                }

                if (versions is not null)
                {
                    ofPayzo.AddSingleton(versions);
                }

                ofPayzo.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(log);
                services?.Invoke(ofPayzo);
            },
            clock,
            [("Banks:Gateways:0:Issuer", home.Address.AbsoluteUri), ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri), database ?? all.QuietDatabase, .. second, .. own]);
    }

    /// <summary>
    /// One more copy of this Payzo, with the same bank, clock and messenger, and with settings that somebody has changed. This one still
    /// runs with the old ones, as while a release goes out.
    /// </summary>
    /// <param name="banks">As in <see cref="Build"/>, only for the new copy.</param>
    /// <param name="settings">All that it has besides the usual ones.</param>
    public Stage StartAgain(BanksInBetween? banks = null, params (string Name, string Value)[] settings) =>
        new(_all, Clock, _bank, Messenger, _start, banks, settings, isAgain: true, _database) { Log = Log, Told = Told, Home = Home };

    /// <summary>The same person with the same phone, whose requests go to this copy.</summary>
    public Person Here(Person person) => person with { Browser = person.Browser.Copy(Http) };

    /// <summary>
    /// Puts the test between a Payzo and its bank. It stands before everything else that Payzo's client does. Otherwise that
    /// would ask again by itself after a lost question, and really wait before it does.
    /// </summary>
    /// <param name="breaksAfter">As in <see cref="Build"/>.</param>
    public static void Listen(IServiceCollection services, Messenger messenger, int? breaksAfter = null)
    {
        var client = GatewayConnection.HttpClientFor("test-banks");
        foreach (var each in (string[])[client, GatewayConnection.HttpClientFor(TestBankServer.AnotherConnection)])
        {
            services.PostConfigure<HttpClientFactoryOptions>(each, options => options.HttpMessageHandlerBuilderActions.Add(
                builder => builder.AdditionalHandlers.Insert(breaksAfter is null ? 0 : builder.AdditionalHandlers.Count, new Handler(messenger))));
        }

        if (breaksAfter is { } failures)
        {
            services.PostConfigure<HttpStandardResilienceOptions>(
                $"{client}-standard", options => (options.CircuitBreaker.MinimumThroughput, options.CircuitBreaker.BreakDuration) = (failures, TimeSpan.FromMinutes(10)));
        }
    }

    /// <summary>The key with which the test bank signs, with its private half.</summary>
    public static ECDsa BankKeyOf(PayzoServer all)
    {
        var key = all.Bank.Services.GetRequiredService<IConfiguration>()["Gateway:Keys:Signing:0"]!;
        return X509Certificate2.CreateFromPem(key, key).GetECDsaPrivateKey()!;
    }

    public async Task<Person> NewPersonAsync(string bank = "jasmine")
    {
        await _all.FirstPayment;
        return await _all.NewPersonAsync(bank, Http, at: Home);
    }

    /// <summary>
    /// Lets two people pay each other before all tests, until that has worked. The very first payment of a process is slow, and the bank can even turn
    /// it away, because it waits only two seconds for Payzo's keys. Payzo then sends it again, as it should. But a test that looks how one payment
    /// stands after one turn can't begin with that one.
    /// </summary>
    public static async Task PayFirstAsync(PayzoServer all)
    {
        await using var stage = Build(all);
        var (payer, recipient) = (await all.NewPersonAsync("jasmine", stage.Http), await all.NewPersonAsync("jasmine", stage.Http));
        Assert.Equal("completed", (await stage.WaitAsync(await payer.PayAsync(recipient, 100), TimeSpan.FromMinutes(4)))[^1].State);
    }

    /// <summary>Tells the test bank how to behave with the payments of this person's account from now on. What isn't named is as usual.</summary>
    public async Task TellBankAsync(Person person, Wish wish)
    {
        await using var scope = _bank.Services.CreateAsyncScope();
        var controls = scope.ServiceProvider.GetRequiredService<TestControls>();
        var account = Assert.Single(await controls.FindAsync(person.Phone, TestContext.Current.CancellationToken), one => one.Number == person.AccountNumber);
        Assert.True(await controls.TellAsync(account.Bank, account.Number, wish, TestContext.Current.CancellationToken));
    }

    /// <summary>The recipient's bank sends money of a payment back now.</summary>
    public async Task SendBackAsync(Guid payment, decimal lira, string reason = "AC04")
    {
        await using var scope = _bank.Services.CreateAsyncScope();
        Assert.Equal(
            ReturnOutcome.SentBack,
            await scope.ServiceProvider.GetRequiredService<TestControls>().SendBackAsync("payzo", $"{payment:N}", new(lira, reason), TestContext.Current.CancellationToken));
    }

    /// <summary>The bank looks once what has happened to the payments, and tells Payzo what is new. By itself it does that every second.</summary>
    public Task SpeakAsync() => _bank.RunAsync("TellPartners");

    /// <summary>The bank looks through its days, for what came later. By itself it asks every minute whether it is time for that.</summary>
    public Task LookThroughDaysAsync() => _bank.RunAsync("LookThroughDays");

    /// <summary>
    /// What the bank has brought to Payzo about a payment by itself, in that order, such as "camt.054.001.08 CRDT". If Payzo didn't take it, its answer
    /// is behind it.
    /// </summary>
    public string[] SaidAbout(Guid payment) => [.. Told.Where(one => one.Text.Contains($"{payment:N}", StringComparison.Ordinal)).Select(one => one.ToString())];

    /// <summary>What is in somebody's account by the bank's own books and the clock here, in hundredths.</summary>
    public Task<long> MoneyAsync(Person person) => _all.MoneyAsync(person, Clock.GetUtcNow());

    /// <summary>Lets some time pass, and then takes care of the payment once.</summary>
    /// <returns>How it stands after that.</returns>
    public async Task<string> TurnAsync(Guid payment, TimeSpan after = default)
    {
        Clock.Advance(after);
        await CarryAsync(payment);
        return await StateAsync(payment);
    }

    /// <summary>Lets time pass turn by turn, as often as Payzo wants to look again, until a state or a time is reached.</summary>
    /// <returns>How it stood after each turn, and how long after the approval that was.</returns>
    public async Task<List<(TimeSpan At, string State)>> WaitAsync(Guid payment, TimeSpan until)
    {
        var (seen, began) = (new List<(TimeSpan, string)>(), DateTimeOffset.Parse(await ReadAsync(payment, "approved_at"), System.Globalization.CultureInfo.InvariantCulture));
        while (true)
        {
            var next = await NextAsync(payment);
            if (next - began > until || (seen is [.., var (_, last)] && last is "completed" or "refused" or "returned"))
            {
                return seen;
            }

            var state = await TurnAsync(payment, next > Clock.GetUtcNow() ? next - Clock.GetUtcNow() : TimeSpan.Zero);
            seen.Add((Clock.GetUtcNow() - began, state));
        }
    }

    /// <summary>When Payzo wants to look at the payment again.</summary>
    public async Task<DateTimeOffset> NextAsync(Guid payment) => DateTimeOffset.Parse(await ReadAsync(payment, "next_at"), System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="stopping">Says when this copy of the server is stopped, as for a new release.</param>
    public async Task CarryAsync(Guid payment, CancellationToken? stopping = null)
    {
        var payer = Guid.Parse(await ReadAsync(payment, "customer_id"));
        await using var scope = _payzo.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(payer);
        using var place = _payzo.Services.GetRequiredService<BankPlaces>().TryTake(await ReadAsync(payment, "from_bank"), PlaceFor.New)!;
        await scope.ServiceProvider.GetRequiredService<PaymentCarrier>().CarryAsync(payment, place, stopping ?? TestContext.Current.CancellationToken);
    }

    /// <summary>Takes somebody's only account away, as if they had removed it, also if Payzo wouldn't let them.</summary>
    public Task RemoveAccountAsync(Person person) =>
        AskAsync($"delete from banks.receiving_accounts where account_id = '{person.Account}'; delete from banks.linked_accounts where id = '{person.Account}'");

    /// <summary>What a copy of the server does right before an instruction goes out.</summary>
    public Task<bool> MayGoOutAsync(Guid payment) => WithStoreAsync(payment, (store, _) => store.NoteSendingAsync(payment, TestContext.Current.CancellationToken));

    /// <summary>What it does when it finds that it can't send any more, and believes that nothing has gone out.</summary>
    public Task<bool> RefuseUnsentAsync(Guid payment) => WithStoreAsync(payment, async (store, seals) =>
    {
        Assert.True(seals.TryOpen(await store.FindAsync(payment, TestContext.Current.CancellationToken), out var open));
        return await store.StepAsync(open, new(PaymentState.Refused, PaymentReason.LinkEnded, OnlyIfUnsent: true), NextTurn.NotBefore(Clock.GetUtcNow()), TestContext.Current.CancellationToken);
    });

    /// <summary>What it does when the bank has shown that it knows the payment.</summary>
    public Task NoteHeardAsync(Guid payment) => WithStoreAsync(payment, async (store, _) =>
    {
        await store.NoteHeardAsync(payment, TestContext.Current.CancellationToken);
        return true;
    });

    private async Task<bool> WithStoreAsync(Guid payment, Func<PaymentStore, Seals, Task<bool>> run)
    {
        await using var scope = _payzo.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await ReadAsync(payment, "customer_id")));
        return await run(scope.ServiceProvider.GetRequiredService<PaymentStore>(), scope.ServiceProvider.GetRequiredService<Seals>());
    }

    /// <summary>These people are only in the database of this stage.</summary>
    public async Task<Guid> IdOfAsync(Person person)
    {
        await using var scope = _payzo.Services.CreateAsyncScope();
        return Assert.NotNull(await scope.ServiceProvider.GetRequiredService<CustomerDirectory>().FindIdAsync(new(person.Phone), TestContext.Current.CancellationToken));
    }

    public Task<string> StateAsync(Guid payment) => ReadAsync(payment, "state");

    public Task<string> ReadAsync(Guid payment, string column) => AskAsync($"select {(column.EndsWith("_at", StringComparison.Ordinal) ? $"to_char({column} at time zone 'utc', 'YYYY-MM-DD\"T\"HH24:MI:SS.US\"Z\"')" : column)} from payments.payments where id = '{payment}'");

    /// <summary>What people have to look at.</summary>
    public Task<string> ReportsAsync(Guid payment) => AskAsync($"select string_agg(reason, ' ' order by at, reason) from payments.reports where payment_id = '{payment}'");

    public Task<string[]> LedgerAsync(Guid payment) => _all.LedgerOfAsync(payment, _database);

    public Task<string> StepsAsync(Guid payment) => _all.StepsOfAsync(payment, _database);

    public Task<string> AskAsync(string sql) => _all.AskAsync(sql, _database);

    public async ValueTask DisposeAsync()
    {
        await _payzo.DisposeAsync();
        if (!_isAgain)
        {
            await _bank.DisposeAsync();
        }
    }

    /// <param name="Text">The ISO message.</param>
    /// <param name="Answer">What Payzo said to it.</param>
    private sealed record Said(string Text, HttpStatusCode Answer)
    {
        public override string ToString()
        {
            var message = XElement.Parse(Text);
            var what = message.Descendants().First(part => part.Name.LocalName is "CdtDbtInd" or "TxSts").Value;
            return $"{message.Name.NamespaceName.Split(':')[^1]} {what}{(Answer == HttpStatusCode.NoContent ? "" : $" {(int)Answer}")}";
        }
    }

    /// <summary>Leads what the bank says by itself to the Payzo of this stage.</summary>
    private sealed class ToPayzo(Func<Uri> payzo, ConcurrentQueue<Said> told) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var jwt = await request.Content!.ReadAsStringAsync(cancellationToken);
            request.RequestUri = new(payzo(), request.RequestUri!.AbsolutePath);
            var answer = await base.SendAsync(request, cancellationToken);
            told.Enqueue(new(JsonElement.Parse(Base64Url.DecodeFromChars(jwt.Split('.')[1])).GetProperty("message").GetString()!, answer.StatusCode));
            return answer;
        }
    }

    private sealed class Handler(Messenger messenger) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var address = request.RequestUri!.AbsolutePath;
            if (address is not ("/payments" or "/payment-status"))
            {
                return await base.SendAsync(request, cancellationToken);
            }

            var message = await request.Content!.ReadAsStringAsync(cancellationToken);
            return await messenger.BringAsync(address, message, BringAsync, cancellationToken);

            async Task<HttpResponseMessage> BringAsync()
            {
                if (address != "/payments" || messenger.GivesUpAfter is not { } happens)
                {
                    return await base.SendAsync(request, cancellationToken);
                }

                // As when its time is over: whoever sent the order hangs up, and the bank notices that.
                using var hangsUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var answer = base.SendAsync(request, hangsUp.Token);
                var happened = happens();
                if (await Task.WhenAny(answer, happened) == answer)
                {
                    // The order isn't where the test wants it. Payzo would take this for silence, and nobody would know why.
                    using var early = await answer;
                    Assert.Fail($"The bank answered {(int)early.StatusCode} too early: {await early.Content.ReadAsStringAsync(cancellationToken)}");
                }

                await happened;
                await hangsUp.CancelAsync();
                return await answer;
            }
        }
    }
}

/// <summary>A clock that only the test moves, and that knows who waits for it.</summary>
internal sealed class StageClock(DateTimeOffset begins) : FakeTimeProvider(begins)
{
    private readonly ConcurrentQueue<TimeSpan> _waits = new();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _waits.Enqueue(dueTime);
        return timer;
    }

    /// <summary>
    /// Returns once somebody waits for exactly this long, such as a bank with an order in its queue. If the clock moved before that, their
    /// time would only begin then, and end later than the test thinks.
    /// </summary>
    public async Task IsWaitedForAsync(TimeSpan time)
    {
        for (var i = 0; !_waits.Contains(time); i++)
        {
            Assert.True(i < 400, $"Nobody waits for {time}.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>Whoever carries the messages from Payzo to the bank, and the answers back.</summary>
internal sealed class Messenger
{
    private readonly ConcurrentQueue<(string Address, string Text)> _brought = new();
    private readonly ConcurrentQueue<string> _signed = new();

    /// <summary>What to do with an order to pay: bring it and give the answer, unless the test says something else.</summary>
    public Func<Func<Task<HttpResponseMessage>>, CancellationToken, Task<HttpResponseMessage>> Orders { get; set; } = Through;

    public Func<Func<Task<HttpResponseMessage>>, CancellationToken, Task<HttpResponseMessage>> Questions { get; set; } = Through;

    /// <summary>
    /// What Payzo waits for before it gives up on an order, instead of a time. A short time isn't the same: the first order of a cold
    /// process needs more than a second until it is where a test wants it, and one that Payzo gave up on before that never gets there.
    /// </summary>
    public Func<Task>? GivesUpAfter { get; set; }

    /// <summary>A bank that takes every message and never answers.</summary>
    public string? SilentBank { get; init; }

    /// <summary>A bank that no message reaches.</summary>
    public string? UnreachableBank { get; set; }

    /// <summary>
    /// What the bank says about a payment instead of what is right: this gets the text of its answer, and gives another one. It is
    /// signed again with the bank's own key, so to Payzo it is the bank's word.
    /// </summary>
    public Func<string, string>? Changes { get; set; }

    /// <summary>The same for the bank's answer to an order.</summary>
    public Func<string, string>? OrderChanges { get; set; }

    /// <summary>The number that every answer of the bank has, instead of one of its own.</summary>
    public string? AnswerNumber { get; set; }

    /// <summary>
    /// Changes what stands on the envelope of every answer: its header, and the claims beside its text, such as when it was written. The bank
    /// signs that too.
    /// </summary>
    public Action<Dictionary<string, object>, Dictionary<string, object>>? OnEnvelopes { get; set; }

    /// <summary>Somebody else, who signs the bank's answers in its place. They still name the bank's key.</summary>
    public ECDsa? Forger { get; set; }

    /// <summary>The bank's key for its signatures, with its private half.</summary>
    public required ECDsa BankKey { get; init; }

    /// <summary>The ISO messages with which Payzo ordered payments, also those that never arrived.</summary>
    public string[] AllOrders => [.. _brought.Where(one => one.Address == "/payments").Select(one => one.Text)];

    public string[] AllQuestions => [.. _brought.Where(one => one.Address == "/payment-status").Select(one => one.Text)];

    /// <summary>Every signed message that has left Payzo or reached it, exactly as it was.</summary>
    public string[] AllSigned => [.. _signed];

    /// <summary>Nothing goes wrong.</summary>
    public static Task<HttpResponseMessage> Through(Func<Task<HttpResponseMessage>> bring, CancellationToken cancellationToken) => bring();

    /// <summary>The message never gets there.</summary>
    public static Task<HttpResponseMessage> Lost(Func<Task<HttpResponseMessage>> bring, CancellationToken cancellationToken) =>
        throw new HttpRequestException("The connection was closed.");

    /// <summary>The bank gets it and does what it says, and its answer is lost.</summary>
    public static async Task<HttpResponseMessage> AnswerLost(Func<Task<HttpResponseMessage>> bring, CancellationToken cancellationToken)
    {
        (await bring()).Dispose();
        throw new HttpRequestException("The connection was closed.");
    }

    public async Task<HttpResponseMessage> BringAsync(string address, string jwt, Func<Task<HttpResponseMessage>> bring, CancellationToken cancellationToken)
    {
        var text = JsonElement.Parse(Base64Url.DecodeFromChars(jwt.Split('.')[1])).GetProperty("message").GetString()!;
        _brought.Enqueue((address, text));
        _signed.Enqueue(jwt);
        // Several banks are behind one gateway, so the envelope doesn't say which one it is.
        var bank = address == "/payments" ? XElement.Parse(text).Descendants().Single(one => one.Name.LocalName == "DbtrAgt").Value : PaymentQuestion.Read(text).Bank;
        if (bank == SilentBank)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (bank == UnreachableBank)
        {
            return await Lost(bring, cancellationToken);
        }

        var answer = address == "/payments"
            ? await ChangeAsync(await Orders(bring, cancellationToken), OrderChanges, cancellationToken)
            : await ChangeAsync(await Questions(bring, cancellationToken), Changes, cancellationToken);
        if (answer.IsSuccessStatusCode)
        {
            await answer.Content.LoadIntoBufferAsync(cancellationToken); // so that Payzo can read it too
            _signed.Enqueue(await answer.Content.ReadAsStringAsync(cancellationToken));
        }

        return answer;
    }

    private async Task<HttpResponseMessage> ChangeAsync(HttpResponseMessage answer, Func<string, string>? change, CancellationToken cancellationToken)
    {
        if ((change is null && AnswerNumber is null && OnEnvelopes is null && Forger is null) || !answer.IsSuccessStatusCode)
        {
            return answer;
        }

        var parts = (await answer.Content.ReadAsStringAsync(cancellationToken)).Split('.');
        var header = JsonSerializer.Deserialize<Dictionary<string, object>>(Base64Url.DecodeFromChars(parts[0]))!;
        var payload = JsonSerializer.Deserialize<Dictionary<string, object>>(Base64Url.DecodeFromChars(parts[1]))!;
        change ??= same => same;
        payload["message"] = $"{payload["message"]}" is ['<', ..] iso ? change(iso) : ChangeIn($"{payload["message"]}");
        payload["jti"] = AnswerNumber ?? payload["jti"];
        OnEnvelopes?.Invoke(header, payload);
        answer.Content = new StringContent(Jws.Sign(header, payload, Forger ?? BankKey), new MediaTypeHeaderValue("application/jwt"));
        return answer;

        // The answer to a question has two messages of ISO in it.
        string ChangeIn(string both)
        {
            var said = JsonSerializer.Deserialize<Dictionary<string, object?>>(both)!;
            foreach (var part in said.Where(one => $"{one.Value}".StartsWith('<')).ToList())
            {
                said[part.Key] = change($"{part.Value}");
            }

            return JsonSerializer.Serialize(said);
        }
    }
}

/// <summary>
/// Stands between Payzo's carrier and the banks, for what a messenger can't do: something that happens at exactly this moment, or
/// goes wrong inside of Payzo.
/// </summary>
internal sealed class BanksInBetween
{
    /// <summary>What happens, once, right before Payzo looks whether it can send an instruction. After that, everything goes on as usual.</summary>
    public Func<Task>? BeforeSending { get; set; }

    public Func<PaymentOrder, Task<SendOutcome>>? Sends { get; set; }

    public Func<PaymentOrder, PaymentSide, Task<BankReply>>? Asks { get; set; }

    public IBankPayments Around(IBankPayments right) => new Both(this, right);

    private sealed class Both(BanksInBetween test, IBankPayments right) : IBankPayments
    {
        public IEnumerable<string> All => right.All;

        public PaymentTimes TimesOf(string bank) => right.TimesOf(bank);

        public bool IsFitForPayments(string bank) => right.IsFitForPayments(bank);

        public bool CanSayWhatArrived(string bank) => right.CanSayWhatArrived(bank);

        public async Task<SendOutcome> SendAsync(PaymentOrder payment, Guid account, Func<CancellationToken, Task<bool>> goesOut, CancellationToken cancellationToken)
        {
            if (test.BeforeSending is { } happens)
            {
                test.BeforeSending = null;
                await happens();
            }

            return await (test.Sends?.Invoke(payment) ?? right.SendAsync(payment, account, goesOut, cancellationToken));
        }

        public Task<BankReply> AskAsync(PaymentOrder payment, PaymentSide side, CancellationToken cancellationToken) =>
            test.Asks?.Invoke(payment, side) ?? right.AskAsync(payment, side, cancellationToken);
    }
}
