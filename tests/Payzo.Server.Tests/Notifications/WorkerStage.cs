using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Notifications;

/// <summary>
/// A Payzo with a database of its own and a worker, for a test about what people are told. Payments take their steps only when the
/// test says so (<see cref="StepAsync"/>), and the worker's clock moves only when the test moves it. What it publishes goes through a
/// real Kafka, and what it sends to phones ends up at <see cref="Push"/>.
/// </summary>
internal sealed class WorkerStage : IAsyncDisposable
{
    private readonly PayzoServer _all;
    private PayzoServer.RunningServer? _worker;

    private WorkerStage(PayzoServer all, string name, PretendPushService push, PayzoServer.RunningServer server) => (_all, Name, Push, Server) = (all, name, push, server);

    /// <summary>Of the database, and of everything that this stage has in Kafka.</summary>
    public string Name { get; }

    public PretendPushService Push { get; }

    public PayzoServer.RunningServer Server { get; }

    public PayzoServer.RunningServer Worker => _worker!;

    /// <summary>The worker's. It begins at the right time.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>What the worker logs.</summary>
    public LogLines Log { get; } = new();

    /// <param name="all">What all tests share.</param>
    /// <param name="name">A name that no other test has.</param>
    /// <param name="isWorking">Whether the worker runs from the start.</param>
    /// <param name="settings">What the server has besides the usual ones.</param>
    public static async Task<WorkerStage> StartAsync(PayzoServer all, string name, bool isWorking = true, params (string Name, string Value)[] settings)
    {
        var database = await all.NewDatabaseAsync(name);
        var stage = new WorkerStage(all, name, await PretendPushService.StartAsync(), all.Start(settings: [database, ("Events:Prefix", name), .. settings]));
        if (isWorking)
        {
            await stage.StartWorkerAsync();
        }

        return stage;
    }

    /// <summary>Starts the worker, as every release does.</summary>
    /// <param name="settings">What it has besides the usual ones. It tries again after a second, so that no test waits for a minute.</param>
    public async Task StartWorkerAsync(params (string Name, string Value)[] settings) =>
        _worker = _all.StartWorker(
            Name, Clock,
            services =>
            {
                Push.Catch(services);
                var cap = services.Single(EventsExtensions.StartsCap);
                services.Remove(cap);
                services.AddSingleton<IHostedService>(provider => new StopsOnce((IHostedService)cap.ImplementationFactory!(provider)));
                services.AddSingleton<ILoggerProvider>(Log);
            },
            [.. await SettingsAsync(), .. settings]);

    private async Task<(string Name, string Value)[]> SettingsAsync() =>
        [("ConnectionStrings:Kafka", await _all.KafkaAsync()), ("Events:Prefix", Name), ("Events:TryAgainEvery", "00:00:01")];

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

    public Task<Person> NewPersonAsync(string bank = "jasmine") => _all.NewPersonAsync(bank, Server.Http);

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
        return await browser.SendAsync(HttpMethod.Put, "/notifications/phone", new { publicKey = phone.MadeFor, subscription = phone.Subscription });
    }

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
    public async Task StepAsync(Guid payment, PaymentState to)
    {
        await using var scope = Server.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await AskAsync($"select customer_id from payments.payments where id = '{payment}'")));
        var store = scope.ServiceProvider.GetRequiredService<PaymentStore>();
        Assert.True(scope.ServiceProvider.GetRequiredService<Seals>().TryOpen(await store.FindAsync(payment, TestContext.Current.CancellationToken), out var open));
        Assert.True(await store.StepAsync(open, new(to, LeftAt: DateTimeOffset.UtcNow), DateTimeOffset.UtcNow, TestContext.Current.CancellationToken));
    }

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
    }
}

/// <summary>Reads what the operator's screens would show.</summary>
internal sealed class EventMetrics : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentDictionary<string, double> _values = [];

    public EventMetrics(IServiceProvider services)
    {
        var factory = services.GetRequiredService<IMeterFactory>();
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Payzo.Events" && instrument.Meter.Scope == factory)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => _values[instrument.Name] = value);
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
