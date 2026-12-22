using Microsoft.EntityFrameworkCore;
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
        builder.Services.AddDbContext<TContext>((services, options) => options
            .UseNpgsql(
                services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Payzo,
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(services.GetRequiredService<CurrentCustomerInterceptor>()));
        builder.Services.AddSingleton(new ModuleDatabase(typeof(TContext)));
    }

    /// <summary>
    /// Brings every module's tables up to date. This is the <c>migrate</c> command: it signs in as
    /// the owner of the tables, which the running server never does.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        foreach (var module in services.GetServices<ModuleDatabase>())
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(module.Context);
            await context.Database.MigrateAsync();
        }
    }

    private sealed record ModuleDatabase(Type Context);
}
