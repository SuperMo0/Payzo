using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using BankGateway.Database;
using BankGateway.Settings;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BankGateway.News;

/// <summary>
/// Brings partners what is written down for them, until they have it. Each message is signed anew for every try, because a signature counts for five
/// minutes, and keeps its number and its text. So a partner that had it already notices that.
/// </summary>
internal sealed partial class NewsSender(
    IServiceScopeFactory scopes, IDataProtectionProvider protection, SignedMessages messages, GatewayKeys keys, IHttpClientFactory http,
    IOptions<GatewaySettings> settings, TimeProvider time, ILogger<NewsSender> logger)
{
    /// <summary>How many messages one copy of the gateway brings to a partner at the same moment.</summary>
    private const int MostAtOnce = 10;

    /// <summary>
    /// How many of these at most were sent before, once a second. After a day on which a partner was away, thousands can wait. They come slowly, so that
    /// they don't use up what the partner takes in a minute, and hold up nothing new: somebody may be watching that payment.
    /// </summary>
    private const int MostAgainAtOnce = 4;

    /// <summary>For all of the answer.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>So long another copy leaves a message alone. If this one stops before it has heard the answer, the message goes out again then.</summary>
    private static readonly TimeSpan Reserved = 3 * Patience;

    private static readonly TimeSpan LongestBackOff = TimeSpan.FromHours(1);

    /// <summary>A partner that wants to be left alone for longer has made a mistake.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

    private readonly ConcurrentDictionary<string, Road> _roads = new();

    /// <summary>
    /// Sends what is due, first what is new, and the oldest of it first. A message that doesn't get there holds up no other one, so partners can't rely on
    /// the order. Only one without any answer does, for as long as <see cref="Patience"/>.
    /// </summary>
    /// <param name="alsoAgain">Whether those come along too that didn't get there before.</param>
    public async Task SendDueAsync(PartnerSettings partner, bool alsoAgain, CancellationToken cancellationToken)
    {
        var road = _roads.GetOrAdd(partner.Id, _ => new());
        var calls = Interlocked.Increment(ref road.Calls);
        do
        {
            if (!await road.Turn.WaitAsync(TimeSpan.Zero, cancellationToken))
            {
                return; // whoever is at it sees that somebody has called, and takes along what is new. The rest waits for the next second.
            }

            try
            {
                calls = Volatile.Read(ref road.Calls);
                var isAnyLeft = true;
                while (isAnyLeft && time.GetUtcNow() >= road.IsClosedUntil)
                {
                    isAnyLeft = await SendSomeAsync(partner, road, alsoAgain ? MostAgainAtOnce : 0, cancellationToken);
                    alsoAgain = false; // the others of them a second later
                }
            }
            finally
            {
                road.Turn.Release();
            }
        }
        while (calls != Volatile.Read(ref road.Calls));
    }

    /// <param name="again">How many of those at most that were sent before.</param>
    /// <returns>False if nothing was due.</returns>
    private async Task<bool> SendSomeAsync(PartnerSettings partner, Road road, int again, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var (database, now) = (scope.ServiceProvider.GetRequiredService<GatewayDbContext>(), time.GetUtcNow());
        var due = await database.News.FromSql(
            $"""
            with fresh as materialized (
              select id from gateway.news where partner = {partner.Id} and try_at <= {now} and tries = 0
              order by try_at, id limit {MostAtOnce - again} for update skip locked),
            again as materialized (
              select id from gateway.news where partner = {partner.Id} and try_at <= {now} and tries > 0
              order by try_at, id limit {again} for update skip locked)
            update gateway.news one set tries = one.tries + 1, try_at = {now + Reserved}
            where one.id in (select id from fresh union all select id from again)
            returning one.*
            """).AsNoTracking().ToListAsync(cancellationToken);
        var later = new List<string>();
        await foreach (var brought in Task.WhenEach(due.Select(item => BringAsync(item, partner, cancellationToken))).WithCancellation(cancellationToken))
        {
            var (item, answer) = await brought;
            var next = WhatNext(item, answer, partner, road, later);
            // The partner has it, so this is written down also if the program is being stopped. Unless it took so long that somebody else is at it.
            await database.News.Where(one => one.Id == item.Id && one.Tries == item.Tries)
                .ExecuteUpdateAsync(one => one.SetProperty(it => it.TryAt, next), CancellationToken.None);
        }

        if (later is [var why, ..])
        {
            ComeLater(later.Count, partner.Id, why);
        }

        return due is not [];
    }

    private async Task<(NewsItem Item, Answer Answer)> BringAsync(NewsItem item, PartnerSettings partner, CancellationToken cancellationToken)
    {
        string text;
        try
        {
            text = item.Open(protection);
        }
        catch (CryptographicException)
        {
            return (item, new("the gateway can't read it any more") { IsHopeless = true });
        }

        var envelope = new Envelope(item.Kind, $"{item.Id:N}", Sender: settings.Value.PublicAddress!.AbsoluteUri, Receiver: partner.Id);
        try
        {
            using var client = http.CreateClient(GatewayExtensions.MessagesClient);
            using var content = new StringContent(messages.Sign(envelope, text, keys.Signing[0]), new MediaTypeHeaderValue("application/jwt"));
            using var response = await client.PostAsync(partner.MessagesAddress, content, cancellationToken);
            return (item, await ReadAsync(response, cancellationToken));
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            return (item, new(error is OperationCanceledException ? "no answer in time" : $"{(error as HttpRequestException)?.HttpRequestError ?? (object)error.GetType().Name}"));
        }
    }

    private async Task<Answer> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return new("") { IsTaken = true };
        }

        var problem = await ProblemInAsync(response, cancellationToken);
        TimeSpan? wait = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - time.GetUtcNow(),
            _ => null,
        };
        return new($"{(int)response.StatusCode} {problem}".TrimEnd())
        {
            // The same message would be refused again. Only the time on it is another one at the next try, for the day on which a clock is wrong.
            IsHopeless = response.StatusCode == HttpStatusCode.RequestEntityTooLarge || (response.StatusCode == HttpStatusCode.BadRequest && problem != "wrong-time"),
            Wait = wait is { } asked ? TimeSpan.FromTicks(Math.Clamp(asked.Ticks, TimeSpan.TicksPerSecond, LongestWait.Ticks)) : null,
            // That holds for whatever else we would bring now.
            ClosesRoad = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable,
        };
    }

    /// <returns>The last part of the type of a problem document (RFC 9457). Only if it is a plain word, because it goes into the log.</returns>
    private static async Task<string?> ProblemInAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentType?.MediaType != "application/problem+json")
        {
            return null;
        }

        try
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var name = body.RootElement.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString()!.Split('/')[^1] : "";
            return name.Length is > 0 and <= 50 && name.All(one => char.IsAsciiLetterLower(one) || one == '-') ? name : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return null; // it is no object
        }
    }

    /// <param name="later">Gets the reason, if the message goes out again.</param>
    /// <returns>When the message goes out again. Null if it never does.</returns>
    private DateTimeOffset? WhatNext(NewsItem item, Answer answer, PartnerSettings partner, Road road, List<string> later)
    {
        var now = time.GetUtcNow();
        if (answer.IsTaken)
        {
            return null;
        }

        if (answer.IsHopeless)
        {
            Refused(item.Id, item.Reference, partner.Id, answer.Why);
            return null;
        }

        if (answer is { ClosesRoad: true, Wait: { } closed })
        {
            road.IsClosedUntil = now + closed;
        }

        var next = now + (answer.Wait ?? BackOff(item.Tries));
        if (next > item.NotedAt + NewsItem.CountsFor)
        {
            GaveUp(item.Id, item.Reference, partner.Id, answer.Why, item.Tries);
            return null;
        }

        later.Add(answer.Why);
        return next;
    }

    /// <summary>A second, two, four and so on, at most an hour.</summary>
    private static TimeSpan BackOff(int tries) => TimeSpan.FromSeconds(Math.Min(Math.Pow(2, tries - 1), LongestBackOff.TotalSeconds));

    /// <summary>The way to one partner. A partner that is silent holds up only what is for itself.</summary>
    private sealed class Road
    {
        /// <summary>How often somebody has wanted to send something. Whoever has the turn sees from it whether anybody came meanwhile.</summary>
        public int Calls;

        /// <summary>One at a time sends to this partner, some messages together.</summary>
        public SemaphoreSlim Turn { get; } = new(1);

        /// <summary>Until then the partner wants nothing from us. Only whoever has the turn changes it.</summary>
        public DateTimeOffset IsClosedUntil { get; set; }
    }

    /// <param name="Why">Why the partner doesn't have it, for the log.</param>
    private sealed record Answer(string Why)
    {
        public bool IsTaken { get; init; }

        /// <summary>Sending it again changes nothing.</summary>
        public bool IsHopeless { get; init; }

        /// <summary>How long the partner wants us to wait, if it says so.</summary>
        public TimeSpan? Wait { get; init; }

        public bool ClosesRoad { get; init; }
    }

    [LoggerMessage(LogLevel.Warning, "{Count} messages didn't get to partner {Partner} yet: {Why}. They are sent again.")]
    private partial void ComeLater(int count, string partner, string why);

    [LoggerMessage(LogLevel.Error, "Message {Id} about payment {Reference} isn't sent to partner {Partner} again: {Why}. Somebody has to look what is wrong.")]
    private partial void Refused(Guid id, string reference, string partner, string why);

    [LoggerMessage(LogLevel.Error, "Message {Id} about payment {Reference} never got to partner {Partner}: {Why}. The gateway gives up after {Tries} tries. Somebody has to talk to the partner.")]
    private partial void GaveUp(Guid id, string reference, string partner, string why, int tries);
}
