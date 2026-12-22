using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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
        foreach (var database in services.GetServices<OwnDatabase>())
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(database.Context);
            await context.Database.MigrateAsync();
        }
    }

    private sealed record OwnDatabase(Type Context);
}
