using BankGateway.CoreSystem;
using BankGateway.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace TestBank.Core;

internal static class PretendCoreExtensions
{
    /// <summary>
    /// One pretend core system for all banks in the gateway's settings. The gateway gets an adapter for each, which opens
    /// the books as a user with few rights.
    /// </summary>
    public static void AddPretendCoreSystem(this IHostApplicationBuilder builder)
    {
        AddBooks<CoreDbContext>(builder.Services, settings => settings.CoreDatabase);
        AddBooks<CoreForGatewayDbContext>(builder.Services, settings => settings.CoreDatabaseForGateway);
        builder.Services.AddKeyedScoped<ICoreSystem>(KeyedService.AnyKey, (services, bank) =>
            ActivatorUtilities.CreateInstance<PretendCoreSystem>(services, (string)bank!));
        builder.Services.AddScoped<TestAccounts>();
        builder.Services.AddHealthChecks()
            .AddNpgSql(services => services.GetRequiredService<IOptions<TestBankSettings>>().Value.CoreDatabase, name: "core")
            .AddNpgSql(services => services.GetRequiredService<IOptions<GatewaySettings>>().Value.Database, name: "gateway");
    }

    public static async Task MigratePretendCoreSystemAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var books = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await books.Database.MigrateAsync();
        var limits = services.GetRequiredService<IOptions<TestBankSettings>>().Value;
        foreach (var bank in services.GetRequiredService<IOptions<GatewaySettings>>().Value.Banks)
        {
            await books.Database.ExecuteSqlAsync(
                $"""
                insert into core.daily_limits (bank, for_account, for_all) values ({bank.Id}, {limits.MostADayFromAccount}, {limits.MostADayFromAll})
                on conflict (bank) do update set for_account = excluded.for_account, for_all = excluded.for_all
                """);
            await books.Database.ExecuteSqlAsync(
                $"insert into core.accounts (bank, number, opened_at) values ({bank.Id}, {TestAccounts.TestMoney}, now()) on conflict do nothing");
        }
    }

    private static void AddBooks<TContext>(IServiceCollection services, Func<TestBankSettings, string> database)
        where TContext : DbContext =>
        services.AddDbContext<TContext>((provider, options) => options
            .UseNpgsql(
                database(provider.GetRequiredService<IOptions<TestBankSettings>>().Value),
                npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", CoreDbContext.Schema))
            .UseSnakeCaseNamingConvention());
}
