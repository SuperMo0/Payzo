using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Payzo.Server.Database;

internal static class DatabaseExtensions
{
    /// <summary>
    /// Registers a module's tables. Each module has its own <see cref="DbContext"/>, database schema
    /// and migrations, so no module reads another one's tables.
    /// </summary>
    public static void AddModuleDatabase<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : DbContext
    {
        // Not AddDbContextPool: each request's context knows the customer of that request.
        builder.Services.TryAddScoped<CurrentCustomer>();
        builder.Services.TryAddScoped<CurrentCustomerInterceptor>();
        builder.AddDatabase<TContext>(schema, services => [services.GetRequiredService<CurrentCustomerInterceptor>()]);
    }

    /// <summary>Registers tables that hold nothing of customers, and that no module owns.</summary>
    public static void AddDatabase<TContext>(
        this IHostApplicationBuilder builder, string schema, Func<IServiceProvider, IInterceptor[]>? interceptors = null)
        where TContext : DbContext
    {
        builder.Services.AddDbContext<TContext>((services, options) => options
            .UseNpgsql(
                services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Payzo,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptors?.Invoke(services) ?? []));
        builder.Services.AddSingleton(new OwnDatabase(typeof(TContext)));
    }

    /// <summary>
    /// Brings all tables up to date. This is the <c>migrate</c> command: it signs in as
    /// the owner of the tables, which the running server never does.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await CheckUsersAsync(services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Payzo);
        foreach (var database in services.GetServices<OwnDatabase>())
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(database.Context);
            await context.Database.MigrateAsync();
        }
    }

    /// <summary>
    /// The migrations give each user its rights, and can't make one. PostgreSQL would only say that a role doesn't exist, somewhere in
    /// the middle.
    /// </summary>
    private static async Task CheckUsersAsync(string owner)
    {
        await using var connection = new NpgsqlConnection(owner);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"select string_agg(name, ', ') from unnest(array['{ServerUser}', '{WorkerUser}']) name where name not in (select rolname from pg_roles)", connection);
        if (await command.ExecuteScalarAsync() is string missing)
        {
            throw new InvalidOperationException(
                $"PostgreSQL has no user {missing}. Make it as in deploy/postgres/init.sql, which runs only when a database is new. On a developer's own computer it is "
                + "easier to begin with an empty one: \"docker compose down --volumes\", and then \"docker compose up --build --wait\".");
        }
    }

    /// <summary>What the servers sign in to the database as.</summary>
    private const string ServerUser = "payzo_app";

    /// <summary>What the worker signs in as.</summary>
    private const string WorkerUser = "payzo_worker";

    private sealed record OwnDatabase(Type Context);
}
