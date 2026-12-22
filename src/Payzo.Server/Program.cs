using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Admin;
using Payzo.Server.Modules.Banks;
using Payzo.Server.Modules.Ledger;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Shops;
using Payzo.Server.Operations;
using StackExchange.Redis;

namespace Payzo.Server;

/// <summary>
/// Starts the server. <c>Main</c> is written out because the module boundary tests can't see code in a
/// file of top-level statements.
/// </summary>
public sealed class Program
{
    private static async Task Main(string[] args)
    {
        IModule[] modules =
        [
            new AccountsModule(),
            new BanksModule(),
            new PaymentsModule(),
            new LedgerModule(),
            new ShopsModule(),
            new AdminModule(),
        ];

        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddOptions<ConnectionStrings>()
            .BindConfiguration(nameof(ConnectionStrings))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IConnectionMultiplexer>(services =>
        {
            var redis = ConfigurationOptions.Parse(services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Redis);
            redis.AbortOnConnectFail = false; // keep trying in the background instead of failing for good
            return ConnectionMultiplexer.Connect(redis);
        });

        builder.AddTelemetry();
        builder.AddHealth();
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Payzo API";
            return Task.CompletedTask;
        }));
        // Numbers are JSON numbers. The default also reads "12" as 12, which is too loose for amounts of money.
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
        foreach (var module in modules)
        {
            module.AddServices(builder);
        }

        var app = builder.Build();

        if (args is ["migrate"])
        {
            await app.Services.MigrateDatabaseAsync();
            return;
        }

        // Every error is RFC 9457 problem details, whether the server fails or just has no answer. The API only
        // speaks JSON, so it ignores what the caller says it accepts: for a browser's text/html, ASP.NET Core
        // would otherwise send plain text or nothing.
        app.Use((context, next) =>
        {
            context.Request.Headers.Accept = default;
            return next(context);
        });
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseRequestLanguage();

        app.MapHealth();
        var api = app.MapGroup("/api/v1").ProducesProblem(StatusCodes.Status500InternalServerError);
        foreach (var module in modules)
        {
            module.MapEndpoints(api);
        }

        await app.RunAsync();
    }
}
