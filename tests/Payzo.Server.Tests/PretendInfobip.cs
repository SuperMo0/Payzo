using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Payzo.Server.Tests;

/// <summary>An SMS that somebody got.</summary>
public sealed record SmsMessage(string To, string Sender, string Text, string MessageId, int ValidForMinutes);

/// <summary>
/// Stands in for Infobip, after <see href="https://www.infobip.com/docs/api/channels/sms">the description of its
/// API</see>. No test sends an SMS to anybody.
/// </summary>
public sealed class PretendInfobip : IAsyncDisposable
{
    public const string ApiKey = "a-key-for-the-tests";

    private readonly WebApplication _app;
    private readonly ConcurrentQueue<SmsMessage> _sent = [];

    private PretendInfobip(WebApplication app) => _app = app;

    public string Address => _app.Urls.Single() + "/";

    /// <summary>Whether it takes messages, or refuses them all.</summary>
    public bool Refuses { get; set; }

    /// <summary>Whether something in front of it answers with a page of its own, so nobody knows what became of a message.</summary>
    public bool IsBroken { get; set; }

    public static async Task<PretendInfobip> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var infobip = new PretendInfobip(app);
        app.MapPost("/sms/3/messages", (Delegate)infobip.SendAsync);
        await app.StartAsync();
        return infobip;
    }

    /// <summary>The SMS that this number got, the oldest first.</summary>
    public SmsMessage[] MessagesOf(string number) => [.. _sent.Where(message => $"+{message.To}" == number)];

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<IResult> SendAsync(HttpContext context)
    {
        if (context.Request.Headers.Authorization != $"App {ApiKey}")
        {
            return Results.Json(
                new { errorCode = "E401", description = "The request lacks valid authentication credentials." },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (IsBroken)
        {
            return Results.Text("<html>Bad Gateway</html>", statusCode: StatusCodes.Status502BadGateway);
        }

        using var body = await JsonDocument.ParseAsync(context.Request.Body);
        var message = Assert.Single(body.RootElement.GetProperty("messages").EnumerateArray());
        var destination = Assert.Single(message.GetProperty("destinations").EnumerateArray());
        var period = message.GetProperty("options").GetProperty("validityPeriod");
        Assert.Equal("MINUTES", period.GetProperty("timeUnit").GetString());
        var id = destination.GetProperty("messageId").GetString()!;
        if (!Refuses)
        {
            _sent.Enqueue(new(
                destination.GetProperty("to").GetString()!, message.GetProperty("sender").GetString()!,
                message.GetProperty("content").GetProperty("text").GetString()!, id, period.GetProperty("amount").GetInt32()));
        }

        return Results.Json(new
        {
            bulkId = "2034072219640523072",
            messages = new[]
            {
                new
                {
                    messageId = id,
                    status = Refuses
                        ? new { groupId = 5, groupName = "REJECTED", id = 12, name = "REJECTED_NOT_ENOUGH_CREDITS", description = "Not enough credits" }
                        : new { groupId = 1, groupName = "PENDING", id = 26, name = "PENDING_ACCEPTED", description = "Message sent to next instance" },
                    destination = destination.GetProperty("to").GetString(),
                },
            },
        });
    }
}
