using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>
/// A Payzo with a database of its own and a worker, for a test about what people are told. Payments take their steps only when the
/// test says so (<see cref="StepAsync"/>), and the worker's clock moves only when the test moves it. What it publishes goes through a
/// real Kafka, and what it sends ends up at <see cref="Push"/>, for phones, and at <see cref="Mail"/>, for emails.
/// </summary>
internal sealed class WorkerStage : IAsyncDisposable
{
    private readonly PayzoServer _all;
    private PayzoServer.RunningServer? _worker;
    private int _movedAfter;

    private static int _addresses = Random.Shared.Next(1_000_000);

    private WorkerStage(PayzoServer all, string name, PretendPushService push, PayzoServer.RunningServer server) => (_all, Name, Push, Server) = (all, name, push, server);

    /// <summary>Of the database, and of everything that this stage has in Kafka.</summary>
    public string Name { get; }

    public PretendPushService Push { get; }

    /// <summary>Takes the emails.</summary>
    public required PretendMailServer Mail { get; init; }

    public PayzoServer.RunningServer Server { get; }

    public PayzoServer.RunningServer Worker => _worker!;

    /// <summary>The worker's. It begins at the right time.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>What the worker and the server log.</summary>
    public required LogLines Log { get; init; }

    /// <param name="all">What all tests share.</param>
    /// <param name="name">A name that no other test has.</param>
    /// <param name="isWorking">Whether the worker runs from the start.</param>
    /// <param name="settings">What the server has besides the usual ones.</param>
    public static async Task<WorkerStage> StartAsync(PayzoServer all, string name, bool isWorking = true, params (string Name, string Value)[] settings) =>
        await StartAsync(all, name, new PretendMailServer(), isWorking, settings);

    /// <summary>The same with a certain mail server.</summary>
    public static async Task<WorkerStage> StartAsync(PayzoServer all, string name, PretendMailServer mail, bool isWorking = true, params (string Name, string Value)[] settings)
    {
        var database = await all.NewDatabaseAsync(name);
        var log = new LogLines();
        var stage = new WorkerStage(
            all, name, await PretendPushService.StartAsync(),
            all.StartWith(services => services.AddSingleton<ILoggerProvider>(log), settings: [database, ("Events:Prefix", name), .. settings]))
        { Mail = mail, Log = log };
        if (isWorking)
        {
            await stage.StartWorkerAsync();
        }

        return stage;
    }

    /// <summary>Starts the worker, as every release does.</summary>
    /// <param name="settings">What it has besides the usual ones. It tries again after a second, so that no test waits for a minute.</param>
    public Task StartWorkerAsync(params (string Name, string Value)[] settings) => StartWorkerAsync(trustsMail: true, settings);

    /// <summary>The same, but it looks at the mail server's certificate as in production, and nobody has signed that one.</summary>
    public Task StartWorkerWithoutTrustAsync() => StartWorkerAsync(trustsMail: false);

    private async Task StartWorkerAsync(bool trustsMail, params (string Name, string Value)[] settings) =>
        _worker = _all.StartWorker(
            Name, Clock,
            services =>
            {
                Push.Catch(services);
                if (trustsMail)
                {
                    Mail.Trust(services);
                }

                var cap = services.Single(EventsExtensions.StartsCap);
                services.Remove(cap);
                services.AddSingleton<IHostedService>(provider => new StopsOnce((IHostedService)cap.ImplementationFactory!(provider)));
                services.AddSingleton<ILoggerProvider>(Log);
            },
            [.. await SettingsAsync(), .. settings]);

    private async Task<(string Name, string Value)[]> SettingsAsync() =>
        [("ConnectionStrings:Kafka", await _all.KafkaAsync()), ("Events:Prefix", Name), ("Events:TryAgainEvery", "00:00:01"), .. Mail.Settings];

    /// <summary>
    /// Another copy of the server, with the same database and a clock that the test moves. It is for what somebody does without a bank: a bank
    /// takes no message whose time is far from its own.
    /// </summary>
    public PayzoServer.RunningServer StartServer(TimeProvider clock, params (string Name, string Value)[] settings) =>
        _all.Start(clock, [("ConnectionStrings:Payzo", new Npgsql.NpgsqlConnectionStringBuilder(_all.AppDatabase) { Database = Name }.ConnectionString), ("Events:Prefix", Name), .. settings]);

    /// <summary>
    /// Stops the worker, as a release does. If it is just sending something, Polly waits for the end of that by the worker's own clock. So
    /// that one goes on meanwhile, or this would never end.
    /// </summary>
    public async Task StopWorkerAsync()
    {
        if (_worker is not { } worker)
        {
            return;
        }

        _worker = null;
        var stops = Task.Run(async () => await worker.DisposeAsync(), CancellationToken.None);
        await UntilAsync(
            () =>
            {
                Clock.Advance(TimeSpan.FromSeconds(stops.IsCompleted ? 0 : 1));
                return Task.FromResult(stops.IsCompleted);
            },
            () => Task.FromResult("The worker doesn't stop."));
        await stops;
    }

    /// <summary>Runs <c>events …</c> as the operator does.</summary>
    public async Task<string> CommandAsync(string command, params (string Name, string Value)[] settings) =>
        await _all.CommandAsync(Name, ["events", .. command.Split(' ')], [.. await SettingsAsync(), .. settings]);

    /// <param name="bank">Where they have their account.</param>
    /// <param name="called">What the bank calls them, if a test wants a certain name.</param>
    public Task<Person> NewPersonAsync(string bank = "jasmine", string? called = null) => _all.NewPersonAsync(bank, Server.Http, called);

    /// <summary>Somebody who can pay, and somebody with a phone that gets notifications.</summary>
    public async Task<(Person Payer, Person Recipient, PretendPhone Phone)> NewPairAsync()
    {
        var (payer, recipient) = (await NewPersonAsync(), await NewPersonAsync());
        return (payer, recipient, await SwitchOnAsync(recipient));
    }

    /// <summary>Somebody switches notifications on in the browser that they are signed in with.</summary>
    /// <param name="language">The one of the app.</param>
    /// <param name="phone">Their browser, if it had them switched on before.</param>
    public async Task<PretendPhone> SwitchOnAsync(Person person, string language = "ar", PretendPhone? phone = null)
    {
        phone ??= Push.NewPhone();
        var answer = await SwitchOnAsync(person.Browser, phone, language);
        Assert.Equal((HttpStatusCode.NoContent, null), (answer.Status, answer.Problem));
        return phone;
    }

    /// <summary>The same, whatever the answer is.</summary>
    public static async Task<Answer> SwitchOnAsync(Browser browser, PretendPhone phone, string language = "ar")
    {
        phone.MadeFor = (await browser.GetAsync("/notifications")).Body.GetProperty("pushKey").GetString();
        browser.Headers["Accept-Language"] = language;
        return await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { pushKey = phone.MadeFor, subscription = phone.Subscription });
    }

    /// <summary>An email address that no other test has.</summary>
    public static string NewAddress(string domain = "mail.example") => $"somebody.{Interlocked.Increment(ref _addresses)}@{domain}";

    /// <summary>Types an email address into Payzo, and approves it with the PIN.</summary>
    public static Task<Answer> AddEmailAsync(Browser browser, string address, string pin = Browser.Pin) =>
        browser.SendAsync(HttpMethod.Put, "/notifications/email", new { address, pin });

    /// <summary>Types the code from the email.</summary>
    public static Task<Answer> TypeCodeAsync(Browser browser, string code) => browser.PostAsync("/notifications/email/code/check", new { code });

    /// <summary>Somebody adds an email address, reads the code there and types it. From then on they get receipts.</summary>
    /// <returns>The address.</returns>
    public async Task<string> GetReceiptsAsync(Browser browser, string? address = null)
    {
        address ??= NewAddress();
        var before = Mail.To(address).Length;
        var added = await AddEmailAsync(browser, address);
        Assert.Equal((HttpStatusCode.NoContent, null), (added.Status, added.Problem));
        var typed = await TypeCodeAsync(browser, (await MailAsync(address, before + 1))[before].Code);
        Assert.Equal((HttpStatusCode.NoContent, null), (typed.Status, typed.Problem));
        return address;
    }

    /// <summary>What arrived at an address, once it is this many.</summary>
    public async Task<ReceivedEmail[]> MailAsync(string address, int count = 1)
    {
        await UntilAsync(
            () => Task.FromResult(Mail.To(address).Length >= count),
            () => Task.FromResult($"The address got {Mail.To(address).Length} emails, and not {count}. {string.Join('\n', Log.All.TakeLast(10))}"));
        return Mail.To(address);
    }

    /// <summary>Waits until the worker has nothing more to do about anybody's code.</summary>
    public Task CodesAreHandledAsync() => UntilAsync(
        async () => await AskAsync(
            """
            select count(*) = 0 from events.published p where "Name" like '%email-code-wanted' and not exists (
              select from events.received r where r."StatusName" = 'Succeeded' and r."Content" like '%' || (p."Content"::json -> 'Value' ->> 'CodeId') || '%')
            """) == "True",
        () => Task.FromResult($"The worker isn't done with a code. {string.Join('\n', Log.All.TakeLast(10))}"));

    /// <summary>What the app shows about somebody's email addresses.</summary>
    public static async Task<(JsonElement Email, JsonElement New)> EmailsOfAsync(Browser browser)
    {
        var answer = await browser.GetAsync("/notifications");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return (answer.Body.GetProperty("email"), answer.Body.GetProperty("newEmail"));
    }

    /// <summary>Waits until the app shows this about the code for a new address.</summary>
    public static Task UntilCodeIsAsync(Browser browser, string state) => UntilAsync(
        async () => (await EmailsOfAsync(browser)).New is { ValueKind: JsonValueKind.Object } added && added.GetProperty("code").GetString() == state,
        async () => $"The code isn't {state}: {(await EmailsOfAsync(browser)).New}");

    /// <summary>Pays, and lets the payment take these steps.</summary>
    public async Task<Guid> PayAsync(Person payer, Person recipient, long amount, string? note = null, params PaymentState[] steps)
    {
        var payment = await payer.PayAsync(recipient, amount, note);
        foreach (var step in steps is [] ? [PaymentState.Completed] : steps)
        {
            await StepAsync(payment, step);
        }

        return payment;
    }

    /// <summary>What a server does when the banks have said so.</summary>
    /// <param name="reason">Why it was refused or came back, if a bank said so.</param>
    public async Task StepAsync(Guid payment, PaymentState to, PaymentReason? reason = null)
    {
        await using var scope = Server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await AskAsync($"select customer_id from payments.payments where id = '{payment}'")));
        var store = scope.ServiceProvider.GetRequiredService<PaymentStore>();
        Assert.True(scope.ServiceProvider.GetRequiredService<Seals>().TryOpen(await store.FindAsync(payment, TestContext.Current.CancellationToken), out var open));
        Assert.True(await store.StepAsync(open, new(to, reason, LeftAt: DateTimeOffset.UtcNow), NextTurn.NotBefore(DateTimeOffset.UtcNow), TestContext.Current.CancellationToken));
    }

    /// <summary>What a server does when a bank answers that a part of a completed payment has gone back.</summary>
    /// <param name="amount">Of this part, in hundredths.</param>
    /// <param name="why">What the payer's bank says about that.</param>
    /// <param name="sides">Which banks have said so, in this order. If none is named, first the payer's and then the recipient's.</param>
    public async Task GoesBackAsync(Guid payment, long amount, WhyRefused why = WhyRefused.AccountNotUsable, params PaymentSide[] sides)
    {
        await using var scope = Server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await AskAsync($"select customer_id from payments.payments where id = '{payment}'")));
        var store = scope.ServiceProvider.GetRequiredService<PaymentStore>();
        Assert.True(scope.ServiceProvider.GetRequiredService<Seals>().TryOpen(await store.FindAsync(payment, TestContext.Current.CancellationToken), out var open));
        foreach (var side in sides is [] ? [PaymentSide.Payer, PaymentSide.Recipient] : sides)
        {
            var way = side == PaymentSide.Payer ? -1 : 1;
            LineAtBank[] lines = [new($"own-{payment}", way * open.Row.Amount), new($"{Guid.NewGuid():N}", -way * amount, DateTimeOffset.UtcNow, side == PaymentSide.Payer ? why : WhyRefused.Other)];
            await store.NoteLinesAsync(
                open, AfterTheEnd.Of(open.Row.State, open.Row.Amount, side == PaymentSide.Payer ? lines : null, side == PaymentSide.Recipient ? lines : null), TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Waits until the worker has nothing more to do about so many events that say that money of this payment went back after its end.</summary>
    public Task IsBackHandledAsync(Guid payment, int count = 1) => UntilAsync(
        async () => await AskAsync(
            $"""select count(*) >= {count} from events.received where "Name" like '%payments.money-back' and "StatusName" = 'Succeeded' and "Content" like '%{payment}%'""") == "True",
        async () => $"The worker isn't done with {count} parts of {payment}: {await AskAsync("select string_agg(concat_ws(' ', \"StatusName\", \"Retries\", \"Content\"), E'\\n') from events.received")} {string.Join('\n', Log.All)}");

    /// <summary>Waits until the worker has nothing more to do about a step of a payment.</summary>
    /// <param name="times">How often the event has come. Usually once.</param>
    public Task IsHandledAsync(Guid payment, PaymentState step = PaymentState.Completed, int times = 1) => UntilAsync(
        async () => await AskAsync(
            $"""select count(*) >= {times} from events.received where "StatusName" = 'Succeeded' and "Content" like '%{payment}","Step":"{step.ToText()}"%'""") == "True",
        async () => $"The worker isn't done with {step} of {payment}: {await AskAsync("select string_agg(concat_ws(' ', \"StatusName\", \"Retries\", \"Content\"), E'\\n') from events.received")} {string.Join('\n', Log.All)}");

    /// <summary>Waits until the worker has tried this often to tell people that a payment is completed.</summary>
    public Task UntilTriedAsync(Guid payment, int tries) => UntilAsync(
        async () => await AskAsync($"""select max("Retries") >= {tries} from events.received where "Content" like '%{payment}","Step":"completed"%'""") == "True",
        () => Task.FromResult($"The event about {payment} doesn't come {tries} times."));

    /// <summary>
    /// The same for something that needs several tries. Whenever the worker says that a try has failed, its clock moves by more than it ever waits
    /// for the next one. Never before that: the worker says only after an answer from when on it tries again, and a try that is under way would run
    /// out of time.
    /// </summary>
    /// <param name="isSo">What it waits for.</param>
    /// <param name="otherwise">What to say if that never comes.</param>
    /// <param name="step">How far the clock moves each time, for a test that must stay within one day.</param>
    public Task UntilLaterAsync(Func<bool> isSo, Func<string> otherwise, TimeSpan? step = null) => UntilAsync(
        () =>
        {
            var failed = Failed;
            if (!isSo() && failed > _movedAfter)
            {
                _movedAfter = failed;
                Clock.Advance(step ?? TimeSpan.FromMinutes(61));
            }

            return Task.FromResult(isSo());
        },
        () => Task.FromResult(otherwise()));

    /// <summary>How many tries the worker has given up so far, to make them once more later.</summary>
    public int Failed => Log.All.Count(line => line.StartsWith("Couldn't send message", StringComparison.Ordinal));

    /// <summary>Waits for a condition, and says what is there instead if it never comes.</summary>
    public static async Task UntilAsync(Func<Task<bool>> isSo, Func<Task<string>> otherwise)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        enough.CancelAfter(TimeSpan.FromSeconds(45));
        while (!await isSo())
        {
            if (enough.IsCancellationRequested)
            {
                Assert.Fail(await otherwise());
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>What a phone got, once it is this many.</summary>
    public static async Task<Pushed[]> GotAsync(PretendPhone phone, int count = 1)
    {
        await UntilAsync(() => Task.FromResult(phone.Got.Length >= count), () => Task.FromResult($"The phone got {phone.Got.Length} notifications, and not {count}."));
        return phone.Got;
    }

    public Task<string> AskAsync(string sql) => _all.AskAsync(sql, Name);

    /// <summary>A test's server is stopped by the test and by its own program, at the same moment. CAP can't take that, so it hears of it once.</summary>
    private sealed class StopsOnce(IHostedService cap) : IHostedService
    {
        private readonly Lock _one = new();
        private Task? _stops;

        public Task StartAsync(CancellationToken cancellationToken) => cap.StartAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken)
        {
            lock (_one)
            {
                return _stops ??= cap.StopAsync(cancellationToken);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopWorkerAsync();
        await Server.DisposeAsync();
        await Push.DisposeAsync();
        await Mail.DisposeAsync();
    }
}

/// <summary>Reads what the operator's screens would show: how things stand now, and for what is counted, how many there were.</summary>
internal sealed class EventMetrics : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentDictionary<string, double> _values = [];

    public EventMetrics(IServiceProvider services)
    {
        var factory = services.GetRequiredService<IMeterFactory>();
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name is "Payzo.Events" or "Payzo.Notifications" && instrument.Meter.Scope == factory)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
            _values.AddOrUpdate(instrument.Name, value, (_, before) => instrument is Counter<long> ? before + value : value));
        _listener.SetMeasurementEventCallback<double>((instrument, value, _, _) => _values[instrument.Name] = value);
        _listener.Start();
    }

    public double? Read(string name)
    {
        _listener.RecordObservableInstruments();
        return _values.TryGetValue(name, out var value) ? value : null;
    }

    public void Dispose() => _listener.Dispose();
}
