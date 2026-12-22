using System.Text.Json;
using Payzo.Server.Modules.Accounts.SignIn;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>A code as it would have reached somebody's phone.</summary>
internal sealed record InboxMessage(string Phone, string Code, DateTimeOffset SentAt);

/// <summary>
/// Stands in for Telegram: it keeps the codes for the developer, and for the browser tests, instead of sending them.
/// The server doesn't start with it outside <c>Development</c> (<see cref="SignInOptions"/>). As a second lock, it
/// answers only if the address in the browser is the computer itself. That one stops an accident, not somebody who
/// writes their own requests.
/// </summary>
internal sealed class DeveloperInbox(IConnectionMultiplexer redis, TimeProvider time) : ICodeSender
{
    private const string Key = "developer-inbox";
    private const int MostMessages = 500;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public CodeChannel Channel => CodeChannel.Telegram;

    public decimal PriceUsd => 0;

    public async Task<Delivery> SendAsync(CodeMessage message)
    {
        var kept = JsonSerializer.Serialize(new InboxMessage(message.Phone.International, message.Code, time.GetUtcNow()));
        var inbox = redis.GetDatabase();
        await inbox.ListLeftPushAsync(Key, kept);
        await inbox.ListTrimAsync(Key, 0, MostMessages - 1);
        await inbox.KeyExpireAsync(Key, Lifetime);
        return new(CodeResult.Sent, CostUsd: 0);
    }

    public async Task<InboxMessage[]> ReadAsync() =>
        [.. (await redis.GetDatabase().ListRangeAsync(Key)).Select(message => JsonSerializer.Deserialize<InboxMessage>(message.ToString())!)];
}

internal static class ReadDeveloperInbox
{
    public static void MapReadDeveloperInbox(this IEndpointRouteBuilder api) =>
        api.MapGet("/developer/inbox", async (HttpRequest request, DeveloperInbox inbox) =>
                request.Host.Host is "localhost" or "127.0.0.1" or "[::1]"
                    ? Results.Ok(await inbox.ReadAsync())
                    : Results.NotFound())
            .AllowAnonymous()
            .ExcludeFromDescription();
}
