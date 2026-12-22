using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;

namespace Payzo.Server.Modules.Accounts.Codes.Providers;

/// <summary>How the server calls those who carry the codes.</summary>
internal static class CodeProviders
{
    /// <summary>
    /// The app waits 10 seconds for an answer. Asking Telegram, sending, and sending once more after a lost answer have to
    /// fit in there.
    /// </summary>
    private static readonly TimeSpan OneTry = TimeSpan.FromSeconds(2.5);

    private static readonly TimeSpan FirstBreak = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LongestBreak = TimeSpan.FromMinutes(5);

    /// <summary>Marks a request that does the same thing once, however often it is sent.</summary>
    private static readonly HttpRequestOptionsKey<bool> SafeToRepeat = new(nameof(SafeToRepeat));

    /// <param name="services">The server's services.</param>
    /// <param name="address">Where the provider is.</param>
    /// <param name="authorization">What shows the provider who we are.</param>
    public static void AddCodeProvider<TSender, TOptions>(
        this IServiceCollection services, Func<TOptions, Uri> address, Func<TOptions, AuthenticationHeaderValue> authorization)
        where TSender : class, ICodeSender
        where TOptions : class
    {
        services.AddHttpClient<TSender>((provider, http) =>
            {
                var options = provider.GetRequiredService<IOptions<TOptions>>().Value;
                http.BaseAddress = address(options);
                http.DefaultRequestHeaders.Authorization = authorization(options);
            })
            // Nobody outside needs the number of our trace.
            .UseSocketsHttpHandler((handler, _) => handler.ActivityHeadersPropagator = null)
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = OneTry;
                resilience.TotalRequestTimeout.Timeout = (2 * OneTry) + TimeSpan.FromSeconds(0.5);
                resilience.Retry.MaxRetryAttempts = 1;
                resilience.Retry.Delay = TimeSpan.FromMilliseconds(200);
                // Every other call may cost money each time.
                resilience.Retry.ShouldHandle = attempt => ValueTask.FromResult(
                    HttpClientResiliencePredicates.IsTransient(attempt.Outcome)
                    && attempt.Context.GetRequestMessage()?.Options.TryGetValue(SafeToRepeat, out _) == true);
                // While the provider is down, people hear it at once instead of waiting for it.
                resilience.CircuitBreaker.MinimumThroughput = 10;
                resilience.CircuitBreaker.FailureRatio = 0.5;
                // Each time it still fails, the break doubles. Nobody knows whether such a question costs money, so each counts
                // for the budget: with breaks of five minutes about 12 cents an hour for each copy of the server.
                resilience.CircuitBreaker.BreakDurationGenerator = failures => ValueTask.FromResult(
                    FirstBreak * Math.Pow(2, Math.Min(failures.HalfOpenAttempts, 10)) is var time && time < LongestBreak ? time : LongestBreak);
            });
        services.AddTransient<ICodeSender>(provider => provider.GetRequiredService<TSender>());
    }

    /// <summary>
    /// Sends one request and reads the answer, whatever its status is.
    /// </summary>
    /// <returns>The answer, or null if it makes no sense.</returns>
    public static async Task<TAnswer?> AskAsync<TAnswer>(
        this HttpClient http, string address, object body, JsonSerializerOptions json, bool isSafeToRepeat = false)
        where TAnswer : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = JsonContent.Create(body, options: json) };
        if (isSafeToRepeat)
        {
            request.Options.Set(SafeToRepeat, true);
        }

        using var answer = await http.SendAsync(request);
        try
        {
            return await answer.Content.ReadFromJsonAsync<TAnswer>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether this error came from calling the provider, and not from a mistake of our own.</summary>
    public static bool IsNoAnswer(this Exception error) => error is HttpRequestException or ExecutionRejectedException;

    /// <summary>Whether the provider certainly never saw the request, so that it can't have cost anything.</summary>
    public static bool WasNeverAsked(this Exception error) => error is
        BrokenCircuitException
        or HttpRequestException
        {
            HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError,
        };

    /// <summary>JSON with names such as <c>phone_number</c>, and without what isn't set.</summary>
    public static JsonSerializerOptions SnakeCase { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>An address that nobody on the way can read or change. A computer's own needs no encryption.</summary>
    public static bool IsPrivate(Uri? address) =>
        address is { IsAbsoluteUri: true } && (address.Scheme == Uri.UriSchemeHttps || address.IsLoopback);
}
