using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Payments.Carrying;
using Payzo.Server.Tests;
using Payzo.Server.Tests.Banks;
using Quartz;
using StackExchange.Redis;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(PayzoServer))]

namespace Payzo.Server.Tests;

/// <summary>
/// The real server, listening on a free port, with its own PostgreSQL and Redis in containers.
/// Tests call it over HTTP, the way the apps do.
/// </summary>
public sealed class PayzoServer : IAsyncLifetime
{
    // The same images as compose.yaml.
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18")
        .WithResourceMapping(FilePath.Of("postgres/init.sql"), DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
        // By itself it takes 100. Many tests have a database of their own, and each copy of the server keeps some open for it.
        .WithCommand("-c", "max_connections=500")
        .Build();

    // By itself it has 16 databases, and RedisOfItsOwn needs more.
    private readonly RedisContainer _redis = new RedisBuilder("redis:8").WithCommand("redis-server", "--databases", "500").Build();

    /// <summary>
    /// What the server needs outside a developer's own computer. The secrets are made anew each time, and Telegram and the
    /// bank are pretend ones.
    /// </summary>
    private (string Name, string Value)[] Settings =>
    [
        ("Keys:DataProtection:0", Certificate),
        ("Keys:Hashing", Hashing),
        ("Keys:BankConnection", BankConnection),
        ("Keys:BankMessages:0", BankMessages),
        ("Keys:BankArchive", BankArchive.Certificate),
        ("Keys:Push:0", Push),
        ("Push:Contact", "https://payzo.example"),
        ("SignIn:CodeSender", "Telegram"),
        ("SignIn:PublicAddress", "https://payzo.example"),
        ("Passkeys:Domain", "payzo.example"),
        ("SignIn:Telegram:Token", PretendTelegram.Token),
        ("SignIn:Telegram:Address", PretendTelegram.Shared.Address),
        // Enough for all tests of a day together. CodeBudgetTests has a small one.
        ("SignIn:DailyBudgetUsd", "1000"),
        // A sum that takes no time. BotCheckTests has the real one.
        ("SignIn:BotCheck:Tries", "2"),
        ("SignIn:BotCheck:Rounds", "1"),
        // Enough for all tests of a minute together. BankDoorTests has small ones.
        ("Banks:MostMessagesAMinute", "1000000"),
        .. Bank.Settings,
    ];

    /// <summary>The certificate that opens the keys in the database.</summary>
    public static string Certificate { get; } = KeysTests.NewCertificate();

    /// <summary>The certificate that shows banks that it is Payzo.</summary>
    public static string BankConnection { get; } = KeysTests.NewCertificate(subject: "CN=payzo");

    /// <summary>The key that signs messages to banks, with its certificate.</summary>
    public static string BankMessages { get; } = KeysTests.NewEllipticCertificate();

    /// <summary>
    /// Locks the messages of banks that the server keeps. The server gets only the certificate. The tests have the private key too,
    /// as whoever keeps it offline has.
    /// </summary>
    internal static (string Certificate, string PrivateKey) BankArchive { get; } = KeysTests.NewArchive();

    /// <summary>Shows whoever carries notifications that they come from Payzo.</summary>
    public static string Push { get; } = KeysTests.NewEllipticCertificate();

    private static readonly string Hashing = KeysTests.NewHashingKey();

    /// <summary>Starts with the first test that needs it, because most don't.</summary>
    private readonly Lazy<Task<KafkaContainer>> _kafka = new(StartKafkaAsync);

    /// <summary>The banks with a gateway's database of their own, by its name.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<TestBankServer>>> _banks = new();

    private readonly Lazy<Task> _firstPayment;

    private RunningServer? _server;
    private TestBankServer? _bank;
    private Uri? _keysOfPayzo;
    private int _redisDatabases;

    public PayzoServer() => _firstPayment = new(() => Payments.Stage.PayFirstAsync(this));

    /// <summary>Is over once a payment has worked in this process (<see cref="Payments.Stage.PayFirstAsync"/>). Whoever waits first starts it.</summary>
    internal Task FirstPayment => _firstPayment.Value;

    /// <summary>Calls the server.</summary>
    public HttpClient Http => _server!.Http;

    /// <summary>The test bank that the server links accounts at.</summary>
    internal TestBankServer Bank => _bank!;

    /// <summary>
    /// A test bank whose gateway has a database of its own, with the same books behind it. For tests in which banks speak by themselves: every copy
    /// of a gateway takes what waits in its database, so two tests would take each other's messages. The same name gives the same one.
    /// </summary>
    internal Task<TestBankServer> BankOfItsOwnAsync(string name) => _banks.GetOrAdd(name, _ => new(async () =>
    {
        await AskAsync($"create database {name} owner test_bank_gateway", database: "postgres");
        return await TestBankServer.StartAsync((user, database) => BankDatabase(user, database == "test_bank_gateway" ? name : database), _keysOfPayzo!);
    })).Value;

    /// <summary>What the server is built from, for the tests of its structure.</summary>
    public IServiceProvider Services => _server!.Services;

    /// <summary>The database, for tests that look at what a thief of it would see.</summary>
    public string OwnerOfEverything => Database("postgres", _postgres.GetConnectionString().Split("Password=")[1].Split(';')[0]);

    /// <summary>The database as the server signs in to it.</summary>
    public string AppDatabase => Database("payzo_app", "local-only-app");

    /// <summary>For a copy of the server whose Redis data no other test sees or changes.</summary>
    public (string Name, string Value) RedisOfItsOwn => ("ConnectionStrings:Redis", $"{Redis},defaultDatabase={Interlocked.Increment(ref _redisDatabases)}");

    /// <summary>
    /// A second database with its tables and keys, for the few tests that change or hold up something for everybody.
    /// They share it.
    /// </summary>
    public (string Name, string Value) SecondDatabase => SettingFor(Second);

    /// <summary>The name of <see cref="SecondDatabase"/>, for <see cref="AskAsync"/>.</summary>
    public const string Second = "payzo_second";

    /// <summary>
    /// A database in which no server takes care of payments by itself. A test does it there, turn by turn, with a clock of its
    /// own (<see cref="Payments.Stage"/>).
    /// </summary>
    public (string Name, string Value) QuietDatabase => SettingFor(Quiet);

    public const string Quiet = "payzo_for_stages";

    /// <summary>
    /// Makes a database with its tables and one key, for one test that breaks something in it. The setting is for the
    /// server, and the name for <see cref="AskAsync"/> and <see cref="MigrateAsync"/>.
    /// </summary>
    public async Task<(string Name, string Value)> NewDatabaseAsync(string name)
    {
        await AskAsync($"create database {name} owner payzo_owner template {Untouched}", database: "postgres");
        return SettingFor(name);
    }

    /// <summary>
    /// A copy as it runs on a developer's own computer, where the codes wait in an inbox. Its keys are those of the
    /// others, because it shares their database.
    /// </summary>
    public RunningServer StartForDeveloper() =>
        Start(settings: [(WebHostDefaults.EnvironmentKey, "Development"), ("SignIn:CodeSender", "DeveloperInbox"), RedisOfItsOwn]);

    /// <summary>For a test that holds something in such a database while others want it.</summary>
    public string ConnectionOfOwner(string name) => In(name, Database("payzo_owner", "local-only-owner"));

    /// <summary>A second copy of the server, with the same database and Redis, and its own settings or clock.</summary>
    public RunningServer Start(TimeProvider? clock = null, params (string Name, string Value)[] settings) => Start(port: 0, clock, settings);

    /// <summary>The same on a port that somebody knows already.</summary>
    public RunningServer Start(int port, TimeProvider? clock = null, params (string Name, string Value)[] settings) =>
        new(AppDatabase, Redis, clock, port, settings: [.. Settings, .. settings]);

    /// <summary>
    /// A copy that also takes care of payments, as every copy does in production. Give it a database of its own. The others here
    /// leave that to the first one, because in the shared database they would take the payments of all tests, each with its own
    /// clock and its own idea of a bank.
    /// </summary>
    public RunningServer StartCarrying(
        (string Name, string Value) database, TimeProvider? clock = null, Action<IServiceCollection>? services = null, params (string Name, string Value)[] settings) =>
        new(AppDatabase, Redis, clock, port: 0, services, carriesPayments: true, [.. Settings, database, .. settings]);

    /// <summary>Another Kafka, for a test that stops it. Dispose it.</summary>
    public static async Task<KafkaContainer> StartKafkaAsync()
    {
        // The same image as compose.yaml.
        var kafka = new KafkaBuilder("apache/kafka-native:4.4.0").WithEnvironment("KAFKA_GROUP_INITIAL_REBALANCE_DELAY_MS", "0").Build();
        await kafka.StartAsync();
        return kafka;
    }

    /// <summary>Kafka, for all tests together. Each has names of its own there (<c>Events:Prefix</c>).</summary>
    public async Task<string> KafkaAsync() => (await _kafka.Value).GetBootstrapAddress();

    /// <summary>The background worker, with its own user of the database. Give it a database of its own (<see cref="Notifications.WorkerStage"/>).</summary>
    public RunningServer StartWorker(string database, TimeProvider? clock = null, Action<IServiceCollection>? services = null, params (string Name, string Value)[] settings) =>
        new(WorkerDatabase(database), Redis, clock, port: 0, services, carriesPayments: true, [.. SettingsOfWorker, ("ConnectionStrings:Payzo", WorkerDatabase(database)), .. settings]);

    /// <summary>It gets no keys for banks and nothing for signing in, so every test of it shows that it doesn't need them.</summary>
    private IEnumerable<(string Name, string Value)> SettingsOfWorker =>
    [
        .. Settings.Where(setting => setting.Name == "SignIn:PublicAddress" || !((string[])["Keys:Bank", "SignIn:", "Passkeys:"]).Any(only => setting.Name.StartsWith(only, StringComparison.Ordinal))),
        ("RunsAs", "Worker"),
        // Nobody is there. A test that wants emails has a PretendMailServer.
        ("Email:Server:Address", "smtps://127.0.0.1:1"),
        ("Email:Server:User", "payzo"),
        ("Email:Server:Password", "nobody-asks"),
        ("Email:Server:From", "receipts@payzo.example"),
        // Enough for all tests of a day together, which count in one Redis.
        ("Email:MostADay", "1000000"),
    ];

    /// <summary>The database as the worker signs in to it.</summary>
    public string WorkerDatabase(string name = "payzo") => Database("payzo_worker", "local-only-worker", name);

    /// <summary>Runs one of the server's commands as the worker's user, and gives what it printed.</summary>
    public async Task<string> CommandAsync(string database, string[] arguments, params (string Name, string Value)[] settings)
    {
        using var command = Run(arguments, WorkerDatabase(database), [.. SettingsOfWorker, ("Logging:LogLevel:Default", "None"), .. settings]);
        var (printed, errors) = (command.StandardOutput.ReadToEndAsync(), command.StandardError.ReadToEndAsync());
        await command.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(command.ExitCode == 0, await printed + await errors);
        return await printed;
    }

    /// <summary>A copy in which a test takes the place of something, such as the connection to a bank.</summary>
    public RunningServer StartWith(Action<IServiceCollection> services, TimeProvider? clock = null, params (string Name, string Value)[] settings) =>
        new(AppDatabase, Redis, clock, port: 0, services, settings: [.. Settings, .. settings]);

    /// <summary>A server with the rights of <c>migrate</c>, for a step that only a release does, such as adding a key.</summary>
    public RunningServer StartAsRelease(string name, params (string Name, string Value)[] settings) =>
        Start(settings: [("ConnectionStrings:Payzo", ConnectionOfOwner(name)), .. settings]);

    /// <summary>A second server whose database does not answer.</summary>
    public RunningServer StartWithoutDatabase() =>
        new("Host=127.0.0.1;Port=1;Database=payzo;Username=payzo_app", Redis, clock: null, settings: Settings);

    /// <summary>A second server whose Redis does not answer.</summary>
    public RunningServer StartWithoutRedis() => new(AppDatabase, "127.0.0.1:1,connectTimeout=200", clock: null, settings: Settings);

    /// <summary>
    /// Tries to run the server as its own program with these settings and no others, and returns what it printed when it
    /// gave up.
    /// </summary>
    public Task<string> RefusesToStartInProductionAsync(params (string Name, string Value)[] settings) =>
        GivesUpAsync(settings);

    /// <summary>The same, with these settings on top of the good ones.</summary>
    public Task<string> RefusesToStartAsync(params (string Name, string Value)[] settings) =>
        GivesUpAsync([.. Settings, .. settings]);

    /// <summary>The same for the worker.</summary>
    public Task<string> WorkerRefusesToStartAsync(params (string Name, string Value)[] settings) =>
        GivesUpAsync([.. SettingsOfWorker, ("ConnectionStrings:Kafka", "127.0.0.1:1"), .. settings]);

    /// <summary>The same with arguments, which are the last place that settings come from. So they stand for any later file.</summary>
    public Task<string> RefusesToStartWithAsync(params string[] arguments) => GivesUpAsync(Settings, arguments);

    private async Task<string> GivesUpAsync((string Name, string Value)[] settings, params string[] arguments)
    {
        using var program = Run(arguments, AppDatabase, [("ASPNETCORE_URLS", "http://127.0.0.1:0"), .. settings]);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var printed = program.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = program.StandardError.ReadToEndAsync(limit.Token);
            await program.WaitForExitAsync(limit.Token);
            Assert.NotEqual(0, program.ExitCode);
            return await printed + await errors;
        }
        catch (OperationCanceledException)
        {
            program.Kill();
            throw new InvalidOperationException("The server started.");
        }
    }

    /// <summary>
    /// Runs the server as its own program, calls one address, and returns everything it printed.
    /// </summary>
    public Task<string> PrintedWhenCallingAsync(string address, params (string Name, string Value)[] settings) =>
        PrintedWhileAsync(
            async http =>
            {
                using var response = await http.GetAsync(address, TestContext.Current.CancellationToken);
            },
            settings);

    /// <summary>Runs the server as its own program while something happens, and returns everything it printed.</summary>
    public async Task<string> PrintedWhileAsync(Func<HttpClient, Task> happens, params (string Name, string Value)[] settings)
    {
        using var program = Run([], AppDatabase, [("ASPNETCORE_URLS", "http://127.0.0.1:0"), .. Settings, .. settings]);
        var printed = new StringBuilder();
        try
        {
            Uri? listening = null;
            while (listening is null)
            {
                var line = await program.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken);
                Assert.NotNull(line);
                printed.AppendLine(line);
                listening = line.Split("Now listening on: ") is [_, var url] ? new Uri(url) : null;
            }

            // Somebody has to read meanwhile. Once 64 kB wait to be read, the server can't print anything more.
            var rest = program.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            using var http = new HttpClient { BaseAddress = listening };
            await happens(http);
            await AskToStopAsync(program);
            return printed.Append(await rest).ToString();
        }
        finally
        {
            program.Kill();
        }
    }

    /// <summary>So that it prints its last lines before it stops.</summary>
    private static async Task AskToStopAsync(Process program)
    {
        if (OperatingSystem.IsWindows())
        {
            program.Kill();
            return;
        }

        using var kill = Process.Start("kill", ["-TERM", $"{program.Id}"]);
        await kill.WaitForExitAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Asks the database one question, as somebody who may see everything.</summary>
    public async Task<string> AskAsync(string sql, string database = "payzo")
    {
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(OwnerOfEverything) { Database = database, Pooling = false }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return $"{await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)}";
    }

    /// <summary>Every name and every value that Redis holds for the servers that share it.</summary>
    public async Task<IReadOnlyList<string>> ReadAllOfRedisAsync()
    {
        var redis = Services.GetRequiredService<IConnectionMultiplexer>();
        var store = redis.GetDatabase();
        var kept = new List<string>();
        await foreach (var key in redis.GetServers()[0].KeysAsync())
        {
            RedisValue[] values = await store.KeyTypeAsync(key) switch
            {
                RedisType.Hash => [.. (await store.HashGetAllAsync(key)).SelectMany(field => (RedisValue[])[field.Name, field.Value])],
                RedisType.Set => await store.SetMembersAsync(key),
                RedisType.String => [await store.StringGetAsync(key)],
                RedisType.None => [], // it ended in between
                var other => throw new NotSupportedException($"{key} is a {other}, and nobody looks into it yet."),
            };
            kept.AddRange([key.ToString(), .. values.Select(value => value.ToString())]);
        }

        return kept;
    }

    /// <summary>The id of the customer with this phone number.</summary>
    public async Task<Guid> IdOfAsync(string number)
    {
        await using var scope = Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<CustomerDirectory>().FindIdAsync(new(number), TestContext.Current.CancellationToken);
        return Assert.NotNull(id);
    }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync(), PretendTelegram.StartAsync());
        // The two have to find each other, so the server's port is chosen before the bank starts.
        var port = TestBankServer.FreePort();
        _keysOfPayzo = new($"http://localhost:{port}/api/v1/bank-keys");
        _bank = await TestBankServer.StartAsync(BankDatabase, _keysOfPayzo);
        await MigrateAsync("payzo");
        await AskAsync($"create database {Second} template payzo", database: "postgres");
        await AskAsync($"create database {Untouched} template payzo", database: "postgres");
        await AskAsync($"create database {Quiet} template payzo", database: "postgres");
        _server = new(AppDatabase, Redis, clock: null, port, services: null, carriesPayments: true, Settings);
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        if (_bank is not null)
        {
            await _bank.DisposeAsync();
        }

        foreach (var bank in _banks.Values)
        {
            await (await bank.Value).DisposeAsync();
        }

        if (_kafka.IsValueCreated)
        {
            await (await _kafka.Value).DisposeAsync();
        }

        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
        await PretendTelegram.Shared.DisposeAsync();
    }

    /// <summary>
    /// With more patience than the server has by itself. A computer that is also building something can leave
    /// the tests waiting for longer than the usual five seconds, and that says nothing about the server.
    /// </summary>
    private string Redis => $"{_redis.GetConnectionString()},asyncTimeout=30000";

    /// <summary>Nobody opens this one, because PostgreSQL copies only a database that nobody is using.</summary>
    private const string Untouched = "payzo_untouched";

    private (string Name, string Value) SettingFor(string database) =>
        ("ConnectionStrings:Payzo", In(database, AppDatabase));

    private static string In(string database, string connection) =>
        connection.Replace("Database=payzo;", $"Database={database};", StringComparison.Ordinal);

    /// <summary>
    /// With as few connections for each server as in compose.yaml. By itself one server takes up to 100, which is all that
    /// PostgreSQL has, and then a test with many requests at once makes others fail.
    /// </summary>
    private string Database(string user, string password, string name = "payzo") =>
        $"Host={_postgres.Hostname};Port={_postgres.GetMappedPublicPort()};Database={name};Username={user};Password={password};Maximum Pool Size=10";

    /// <summary>The databases of the test bank, each as one of its two users.</summary>
    internal string BankDatabase(string user, string name) => Database(user, $"local-only-{user["test_bank_".Length..]}", name);

    /// <summary>Runs the server's own <c>migrate</c> command, as the local stack and every release do.</summary>
    public async Task MigrateAsync(string database)
    {
        using var migrate = Run(["migrate"], ConnectionOfOwner(database), Settings);
        var printed = await migrate.StandardOutput.ReadToEndAsync();
        await migrate.WaitForExitAsync();
        Assert.True(migrate.ExitCode == 0, printed);
    }

    private Process Run(string[] arguments, string database, (string Name, string Value)[] settings)
    {
        var command = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
            Environment =
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["ConnectionStrings__Payzo"] = database,
                ["ConnectionStrings__Redis"] = Redis,
            },
        };
        foreach (var (name, value) in settings)
        {
            command.Environment[name.Replace(":", "__", StringComparison.Ordinal)] = value;
        }

        return Process.Start(command)!;
    }

    public sealed class RunningServer : WebApplicationFactory<Program>
    {
        private readonly string _database;
        private readonly string _redis;
        private readonly TimeProvider? _clock;
        private readonly Action<IServiceCollection>? _services;
        private readonly bool _carriesPayments;
        private readonly (string Name, string Value)[] _settings;

        public RunningServer(
            string database, string redis, TimeProvider? clock = null, int port = 0, Action<IServiceCollection>? services = null,
            bool carriesPayments = false, params (string Name, string Value)[] settings)
        {
            _database = database;
            _redis = redis;
            _clock = clock;
            _services = services;
            _carriesPayments = carriesPayments;
            _settings = settings;
            UseKestrel(port);
            // The tests keep cookies themselves (see Browser), and share this client.
            ClientOptions.HandleCookies = false;
            Http = CreateClient();
        }

        public HttpClient Http { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Payzo", _database);
            builder.UseSetting("ConnectionStrings:Redis", _redis);
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
            foreach (var (name, value) in _settings)
            {
                builder.UseSetting(name, value);
            }

            if (_clock is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton(_clock);
                    if (!_settings.Any(setting => setting.Name == "ConnectionStrings:Payzo" && !setting.Value.Contains($"Database={Quiet};", StringComparison.Ordinal)))
                    {
                        // Most copies share one database, and all stages another one. One with its clock ahead would do the work at fixed times for all of
                        // them, too early by theirs: it would give a permission back that a bank gave just now.
                        services.Remove(services.Single(service => service.ImplementationType == typeof(QuartzHostedService)));
                    }
                });
            }

            if (!_carriesPayments)
            {
                builder.ConfigureTestServices(services => services.Remove(services.Single(service => service.ImplementationType == typeof(CarryPayments))));
            }

            if (_services is not null)
            {
                builder.ConfigureTestServices(_services);
            }
        }
    }
}
