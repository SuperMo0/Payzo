using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Admin;
using Payzo.Server.Modules.Banks;
using Payzo.Server.Modules.Ledger;
using Payzo.Server.Modules.Notifications;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Shops;
using Payzo.Server.Operations;
using Payzo.Server.Security;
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
            new NotificationsModule(),
        ];

        var builder = WebApplication.CreateBuilder(args);
        // The largest request is a small form. web/Caddyfile has the same limit.
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);

        builder.Services.AddOptions<ConnectionStrings>()
            .BindConfiguration(nameof(ConnectionStrings))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.AddSecurity();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<RateLimits>();
        builder.Services.AddSingleton<IConnectionMultiplexer>(services =>
        {
            var redis = ConfigurationOptions.Parse(services.GetRequiredService<IOptions<ConnectionStrings>>().Value.Redis);
            redis.AbortOnConnectFail = false; // keep trying in the background instead of failing for good
            return ConnectionMultiplexer.Connect(redis);
        });

        builder.AddClientAddress();
        builder.AddTelemetry();
        builder.AddHealth();
        builder.AddEvents();
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "Payzo API";
                return Task.CompletedTask;
            });
            // Only requests refuse fields they don't know. An answer can get new ones, and older apps ignore them.
            options.AddSchemaTransformer((schema, context, _) =>
            {
                schema.AdditionalPropertiesAllowed |= context.ParameterDescription is null;
                return Task.CompletedTask;
            });
        });
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            // Numbers are JSON numbers. The default also reads "12" as 12, which is too loose for amounts of money.
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            // A field that no endpoint asked for is a mistake, or somebody trying their luck.
            options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.Converters.Add(
                new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        });
        builder.Services.AddValidation();
        // A request that makes no sense gets the same answer on a developer's computer as in production.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        builder.Services.AddAuthorization();
        foreach (var module in modules)
        {
            module.AddServices(builder);
        }

        var isWorker = builder.IsWorker();
        var app = builder.Build();

        switch (args)
        {
            case ["migrate"]:
                await app.Services.MigrateDatabaseAsync();
                app.Services.CheckKeys();
                await app.Services.MakeKeyIfNeededAsync();
                return;
            case ["events", .. var command]:
                Console.WriteLine(await EventCommands.RunAsync(app.Services, string.Join(' ', command)));
                return;
        }

        // Before anything uses a setting, so that everything that is wrong with them is reported together.
        await app.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
        app.Services.CheckKeys();
        // Connects to Redis now. Connecting blocks a thread, and many first requests at once would block all of them, for up
        // to half a minute. Without Redis, the server still starts, after the time that connecting may take.
        _ = app.Services.GetRequiredService<IConnectionMultiplexer>();
        if (isWorker)
        {
            app.MapHealth();
            await app.RunAsync(); // it answers nobody but whoever wants to know whether it is well
            return;
        }

        app.UseForwardedHeaders();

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
        app.UseOwnPagesOnly();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealth();
        // Only signed-in people may call an endpoint, unless it says AllowAnonymous.
        var api = app.MapGroup("/api/v1").RequireAuthorization()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        foreach (var module in modules)
        {
            module.MapEndpoints(api);
        }

        await app.RunAsync();
    }
}
