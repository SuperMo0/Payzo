using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Payzo.Server.Operations;

/// <summary>
/// Which requests to others may be sent again by themselves when no answer comes. By itself, .NET's handler for outside
/// calls repeats every one, and a payment that is sent twice can move money twice.
/// </summary>
internal static class SafeToRepeat
{
    private static readonly HttpRequestOptionsKey<bool> Mark = new(nameof(SafeToRepeat));

    /// <summary>For a request that does the same thing once, however often it is sent.</summary>
    public static HttpRequestMessage MarkAsSafeToRepeat(this HttpRequestMessage request)
    {
        request.Options.Set(Mark, true);
        return request;
    }

    /// <summary>Repeats only what is marked, and <c>GET</c>, which never changes anything (RFC 9110, 9.2.1).</summary>
    public static void RepeatOnlyWhatIsSafe(this HttpRetryStrategyOptions retry) =>
        retry.ShouldHandle = attempt => ValueTask.FromResult(
            HttpClientResiliencePredicates.IsTransient(attempt.Outcome)
            && attempt.Context.GetRequestMessage() is { } request
            && (request.Method == HttpMethod.Get || request.Options.TryGetValue(Mark, out _)));
}
