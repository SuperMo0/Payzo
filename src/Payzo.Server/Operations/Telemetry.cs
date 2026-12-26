using Microsoft.Extensions.Logging.Console;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Payzo.Server.Operations;

/// <summary>
/// Traces, metrics and logs, sent to an OpenTelemetry Collector. The collector removes personal data
/// before anything is stored (<c>deploy/telemetry/collector.yaml</c>). Logs are also printed.
/// </summary>
internal static class Telemetry
{
    public static void AddTelemetry(this IHostApplicationBuilder builder)
    {
        // ASP.NET Core logs the full address of every request, and an address can hold personal data.
        // The traces show the requests instead.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        // OpenIddict logs what it sends to banks and gets from them, such as a phone number or a code.
        builder.Logging.AddFilter("OpenIddict", LogLevel.Warning);
        // And this one the address of every request to a bank.
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        builder.Logging.AddConsoleFormatter<MaskingConsoleFormatter, ConsoleFormatterOptions>()
            .AddConsole(options => options.FormatterName = MaskingConsoleFormatter.FormatterName);

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(builder.IsWorker() ? "payzo-worker" : "payzo-server"))
            .WithTracing(tracing => tracing
                // Every open app asks for arrivals every few seconds. A trace of each would be more than all others together. The metrics
                // count them, with how long they took and what went wrong.
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health") && !context.Request.Path.StartsWithSegments("/api/v1/arrivals"))
                .AddSource("System.Net.Http") // the calls to others: their address, never what was sent
                .AddNpgsql())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter("Npgsql", "Payzo.*"))
            // Sends "Code {Code} sent" and the code separately, so the collector can mask it by its name.
            .WithLogging(configureBuilder: null, options => options.IncludeFormattedMessage = false);

        // Set by the environment the server runs in; without it (in tests, for example) nothing is sent.
        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }
    }
}
