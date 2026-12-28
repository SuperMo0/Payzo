using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankGateway;
using BankGateway.CoreSystem;
using Microsoft.Extensions.Options;
using TestBank.Core;

namespace TestBank.Controls;

internal static class ControlsExtensions
{
    /// <summary>
    /// Adds the controls, but only if the settings give them a port. Without one, there is no code in the way of a payment or a message that would look at
    /// them, and no address that would take one. Where the public may sign up, the bank doesn't even start with them. That is everywhere but in
    /// the two environments named here, also where somebody has written "Prod".
    /// </summary>
    public static void AddTestControls(this IHostApplicationBuilder builder)
    {
        const string setting = $"{TestBankSettings.Section}:{nameof(TestBankSettings.ControlsPort)}";
        if (builder.Configuration.GetValue<int>(setting) == 0)
        {
            return;
        }

        if (!builder.Environment.IsDevelopment() && !builder.Environment.IsStaging())
        {
            throw new InvalidOperationException(
                $"{setting} is for a developer's computer, for tests and for staging, and this is \"{builder.Environment.EnvironmentName}\". Where the public signs up, nobody may tell the bank how to behave.");
        }

        builder.Services.AddScoped<TestControls>();
        builder.Services.AddKeyedScoped<ICoreSystem>(KeyedService.AnyKey, (services, bank) =>
            ActivatorUtilities.CreateInstance<UnkindCoreSystem>(services, (string)bank!, ActivatorUtilities.CreateInstance<PretendCoreSystem>(services, (string)bank!)));
        builder.Services.AddHttpClient(GatewayExtensions.MessagesClient)
            .AddHttpMessageHandler(services => new UnkindMessenger(services.GetRequiredService<IServiceScopeFactory>(), services.GetRequiredService<TimeProvider>()));
        builder.Services.AddHostedService<ControlsServer>();
    }
}

/// <summary>
/// The address of the controls. It is a web server of its own, on a port of its own, and the bank's usual one knows nothing of it. So
/// whatever stands in front of the bank, and whatever somebody writes into a request, leads to no control. It isn't an ordinary endpoint
/// with a rule about the host or the port: the host is what the request itself says.
/// </summary>
internal sealed class ControlsServer(IServiceProvider bank, IOptions<TestBankSettings> settings, ILoggerFactory loggers) : IHostedService, IAsyncDisposable
{
    private WebApplication? _app;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // An empty one, because the usual one would also listen where the settings tell the bank to.
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            if (settings.Value.ControlsForOtherComputers)
            {
                options.ListenAnyIP(settings.Value.ControlsPort);
            }
            else
            {
                options.ListenLocalhost(settings.Value.ControlsPort);
            }
        });
        builder.Services.AddRoutingCore();
        builder.Services.AddSingleton(loggers);
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            // A slip in a name would otherwise do nothing, and nobody would know why.
            options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        });
        _app = builder.Build();
        Map(_app);
        return _app.StartAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => _app?.StopAsync(cancellationToken) ?? Task.CompletedTask;

    public ValueTask DisposeAsync() => _app?.DisposeAsync() ?? ValueTask.CompletedTask;

    private void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/accounts/search", (WhoseAccounts person, CancellationToken cancellationToken) =>
            WhatIsWrong(person) is { } problem ? Task.FromResult(problem) : WithAsync(async controls => Results.Ok(await controls.FindAsync(person.Phone, cancellationToken))));

        app.MapPost("/accounts/{bankId}/{number}", (string bankId, string number, Wish wish, CancellationToken cancellationToken) =>
            (WhatIsWrong(wish) ?? WhatIsWrong(wish.GivesBack)) is { } problem
                ? Task.FromResult(problem)
                : WithAsync(async controls => await controls.TellAsync(bankId, number, wish, cancellationToken) ? Results.NoContent() : Results.NotFound()));

        app.MapPost("/payments/{partner}/{reference}/returns", (string partner, string reference, Return back, CancellationToken cancellationToken) =>
            WhatIsWrong(back) is { } problem
                ? Task.FromResult(problem)
                : WithAsync(async controls => await controls.SendBackAsync(partner, reference, back, cancellationToken) switch
                {
                    ReturnOutcome.SentBack => Results.NoContent(),
                    ReturnOutcome.UnknownPayment => Results.NotFound(),
                    _ => Results.Conflict("More would come back than there is."),
                }));
    }

    private async Task<IResult> WithAsync(Func<TestControls, Task<IResult>> run)
    {
        await using var scope = bank.CreateAsyncScope();
        return await run(scope.ServiceProvider.GetRequiredService<TestControls>());
    }

    private static IResult? WhatIsWrong(object? said)
    {
        var problems = new List<ValidationResult>();
        return said is null || Validator.TryValidateObject(said, new ValidationContext(said), problems, validateAllProperties: true)
            ? null
            : Results.BadRequest(problems.Select(problem => problem.ErrorMessage));
    }
}
