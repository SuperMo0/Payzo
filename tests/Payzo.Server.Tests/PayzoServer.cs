using System.Diagnostics;
using System.Text;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Payzo.Server.Tests;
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
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:8").Build();

    private RunningServer? _server;

    /// <summary>Calls the server.</summary>
    public HttpClient Http => _server!.Http;

    /// <summary>What the server is built from, for the tests of its structure.</summary>
    public IServiceProvider Services => _server!.Services;

    /// <summary>A second server whose database does not answer.</summary>
    public RunningServer StartWithoutDatabase() =>
        new("Host=127.0.0.1;Port=1;Database=payzo;Username=payzo_app", _redis.GetConnectionString());

    /// <summary>A second server whose Redis does not answer.</summary>
    public RunningServer StartWithoutRedis() => new(AppDatabase, "127.0.0.1:1,connectTimeout=200");

    /// <summary>
    /// Runs the server as its own program, calls one address, and returns everything it printed.
    /// </summary>
    public async Task<string> PrintedWhenCallingAsync(string address, params (string Name, string Value)[] settings)
    {
        using var program = Run([], AppDatabase, [("ASPNETCORE_URLS", "http://127.0.0.1:0"), .. settings]);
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

            using var http = new HttpClient { BaseAddress = listening };
            using var response = await http.GetAsync(address, TestContext.Current.CancellationToken);
        }
        finally
        {
            program.Kill();
        }

        return printed.Append(await program.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).ToString();
    }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());
        await MigrateAsync(Database("payzo_owner", "local-only-owner"));
        _server = new RunningServer(AppDatabase, _redis.GetConnectionString());
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
    }

    private string AppDatabase => Database("payzo_app", "local-only-app");

    private string Database(string user, string password) =>
        $"Host={_postgres.Hostname};Port={_postgres.GetMappedPublicPort()};Database=payzo;Username={user};Password={password}";

    /// <summary>Runs the server's own <c>migrate</c> command, as the local stack and every release do.</summary>
    private async Task MigrateAsync(string database)
    {
        using var migrate = Run(["migrate"], database, []);
        var printed = await migrate.StandardOutput.ReadToEndAsync();
        await migrate.WaitForExitAsync();
        Assert.True(migrate.ExitCode == 0, printed);
    }

    private Process Run(string[] arguments, string database, (string Name, string Value)[] settings)
    {
        var command = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, .. arguments])
        {
            RedirectStandardOutput = true,
            Environment =
            {
                ["ConnectionStrings__Payzo"] = database,
                ["ConnectionStrings__Redis"] = _redis.GetConnectionString(),
            },
        };
        foreach (var (name, value) in settings)
        {
            command.Environment[name] = value;
        }

        return Process.Start(command)!;
    }

    public sealed class RunningServer : WebApplicationFactory<Program>
    {
        private readonly string _database;
        private readonly string _redis;

        public RunningServer(string database, string redis)
        {
            _database = database;
            _redis = redis;
            UseKestrel(0);
            Http = CreateClient();
        }

        public HttpClient Http { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Payzo", _database);
            builder.UseSetting("ConnectionStrings:Redis", _redis);
            builder.UseSetting("Logging:LogLevel:Default", "Warning");
        }
    }
}
