using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;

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
    /// <exception cref="NoAnswerException">There was none.</exception>
    public static async Task<TAnswer?> AskAsync<TAnswer>(
        this HttpClient http, string address, object body, JsonSerializerOptions json, bool isSafeToRepeat = false)
        where TAnswer : class
    {
        var question = new Question(JsonSerializer.SerializeToUtf8Bytes(body, json));
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = question };
        if (isSafeToRepeat)
        {
            request.Options.Set(SafeToRepeat, true);
        }

        try
        {
            using var answer = await http.SendAsync(request);
            return await answer.Content.ReadFromJsonAsync<TAnswer>(json);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (Exception error) when (error is HttpRequestException or ExecutionRejectedException)
        {
            throw new NoAnswerException(error, question.HasLeft);
        }
    }

    /// <summary>
    /// What we ask, as JSON. .NET takes it only once there is a connection that is encrypted and to the right server. So as
    /// long as nobody took it, it never left, whatever went wrong.
    /// </summary>
    private sealed class Question : ByteArrayContent
    {
        public Question(byte[] json) : base(json) => Headers.ContentType = new("application/json");

        public bool HasLeft { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            HasLeft = true;
            return base.SerializeToStreamAsync(stream, context);
        }
    }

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

/// <summary>A provider didn't answer in time, or couldn't be reached.</summary>
/// <param name="cause">What went wrong.</param>
/// <param name="wasAsked">Whether it may have read what we asked. If not, it can't have cost anything.</param>
internal sealed class NoAnswerException(Exception cause, bool wasAsked) : Exception("The provider gave no answer.", cause)
{
    public bool WasAsked => wasAsked;

    /// <summary>For the log.</summary>
    public string Reason => InnerException!.GetType().Name;
}
