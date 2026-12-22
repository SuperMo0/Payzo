using System.Diagnostics;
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

    /// <summary>A second server whose database does not answer.</summary>
    public RunningServer StartWithoutDatabase() =>
        new("Host=127.0.0.1;Port=1;Database=payzo;Username=payzo_app", _redis.GetConnectionString());

    /// <summary>A second server whose Redis does not answer.</summary>
    public RunningServer StartWithoutRedis() => new(AppDatabase, "127.0.0.1:1,connectTimeout=200,asyncTimeout=200");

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
        var command = new ProcessStartInfo("dotnet", [typeof(Program).Assembly.Location, "migrate"])
        {
            Environment =
            {
                ["ConnectionStrings__Payzo"] = database,
                ["ConnectionStrings__Redis"] = _redis.GetConnectionString(),
            },
        };
        using var migrate = Process.Start(command)!;
        await migrate.WaitForExitAsync();
        Assert.Equal(0, migrate.ExitCode);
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
