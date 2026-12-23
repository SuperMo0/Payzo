using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Security;
using StackExchange.Redis;

namespace Payzo.Server.Modules.Payments.Repeats;

/// <summary>
/// Makes a request that creates something or moves money count once, however often the app sends it: the
/// <c>Idempotency-Key</c> header (draft-ietf-httpapi-idempotency-key-header-09). The first result is saved in the same
/// transaction as what the request did, so neither is ever there without the other.
/// </summary>
/// <remarks>
/// <para>
/// PostgreSQL alone makes sure that something happens once: the key is part of the table's primary key. Redis only says
/// "it is still running" to a second request that comes meanwhile. So nothing happens twice, also if Redis loses its data.
/// </para>
/// <para>
/// A request that was refused has done nothing, so nothing is kept, and the same key can be tried again, for example with the
/// right PIN.
/// </para>
/// <para>
/// IdempotentAPI is the package for this in .NET. It keeps the answers in a cache, apart from what the request did. So after a
/// crash between the two, the same request could pay again.
/// </para>
/// </remarks>
internal sealed class Turns(
    PaymentsDbContext database, CurrentCustomer customer, IConnectionMultiplexer redis, KeyedHash hash, PersonalDataEncryption encryption,
    IOptions<JsonOptions> json, TimeProvider time)
{
    public const string Header = "Idempotency-Key";

    /// <summary>How long the first result can be asked for again.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromHours(24);

    /// <summary>Longer than any request takes. If the server stops in the middle, the next try has to wait for this at most.</summary>
    private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(30);

    /// <summary>Lets a request go on if it is the first with its key.</summary>
    /// <param name="header">What came in the header: a UUID in quotes.</param>
    /// <param name="what">Which endpoint it is.</param>
    /// <param name="request">Everything that has to be the same when it comes again. Never a PIN.</param>
    public async Task<Turn> TakeAsync(string? header, string what, object request, CancellationToken cancellationToken)
    {
        if (header is not ['"', .. var inside, '"'] || !Guid.TryParseExact(inside, "D", out var key))
        {
            return new(RepeatProblems.NoKey);
        }

        var fingerprint = hash.Of("idempotency", JsonSerializer.Serialize(new { what, request }, json.Value.SerializerOptions));
        var (name, token) = ($"turn:{customer.Id}:{key}", Guid.NewGuid().ToString());
        var isMine = await redis.GetDatabase().LockTakeAsync(name, token, LongestTurn);

        var goesOn = false;
        try
        {
            // Looked at after taking the turn, so a request that has ended a moment ago is found.
            if (await FindAsync(key, fingerprint, cancellationToken) is { } first)
            {
                return new(first);
            }

            goesOn = isMine;
            return isMine ? new(answer: null, this, key, fingerprint, GiveBackAsync) : new(RepeatProblems.StillRunning);
        }
        finally
        {
            // Also if the database doesn't answer, or the phone has hung up. Otherwise the next try would have to wait for nothing.
            if (isMine && !goesOn && key == Guid.Empty)
            {
                await GiveBackAsync();
            }
        }

        Task GiveBackAsync() => redis.GetDatabase().LockReleaseAsync(name, token);
    }

    /// <summary>What was answered the first time, or that the key belongs to something else.</summary>
    private async Task<IResult?> FindAsync(Guid key, string fingerprint, CancellationToken cancellationToken)
    {
        var oldest = time.GetUtcNow() - Kept;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var first = await database.FirstResults.AsNoTracking().SingleOrDefaultAsync(result => result.Key == key && result.At > oldest, cancellationToken);
        return first is null ? null
            : first.Fingerprint != fingerprint ? RepeatProblems.OtherContent
            : Results.Content(encryption.Decrypt(first.Body, PlaceOf(key)), "application/json", statusCode: first.Status);
    }

    private async Task<IResult?> KeepAsync<T>(Guid key, string fingerprint, int status, T body, CancellationToken cancellationToken)
    {
        _ = database.Database.CurrentTransaction ?? throw new InvalidOperationException("A result belongs into the transaction of what was done.");
        var now = time.GetUtcNow();
        var oldest = now - Kept;
        await database.FirstResults.Where(result => result.At <= oldest).ExecuteDeleteAsync(cancellationToken); // the customer's own
        var text = JsonSerializer.Serialize(body, json.Value.SerializerOptions);
        var kept = await database.Database.ExecuteSqlAsync(
            $"""
            insert into payments.first_results (customer_id, key, fingerprint, status, body, at)
            values ({customer.Id}, {key}, {fingerprint}, {status}, {encryption.Encrypt(text, PlaceOf(key)).Value}, {now})
            on conflict do nothing
            """,
            cancellationToken);
        return kept == 1 ? Results.Content(text, "application/json", statusCode: status) : null;
    }

    private string PlaceOf(Guid key) => $"payments.first_results.body/{customer.Id}/{key}";

    /// <param name="answer">What to answer at once, because there is nothing left to do. Null for the first request.</param>
    internal sealed class Turn(IResult? answer, Turns? turns = null, Guid key = default, string fingerprint = "", Func<Task>? end = null) : IAsyncDisposable
    {
        public bool IsFirst([NotNullWhen(false)] out IResult? repeated)
        {
            repeated = answer;
            return answer is null;
        }

        /// <summary>
        /// Keeps the result, in the transaction in which the request does its work. Call it before that commits.
        /// </summary>
        /// <returns>
        /// The answer to give. Null if another request with this key has done its work in the meantime. Then roll back, and
        /// answer with <see cref="AgainAsync"/>.
        /// </returns>
        public Task<IResult?> KeepAsync<T>(int status, T body, CancellationToken cancellationToken) =>
            turns!.KeepAsync(key, fingerprint, status, body, cancellationToken);

        /// <summary>The first result, for a request that was a moment too late.</summary>
        public async Task<IResult> AgainAsync(CancellationToken cancellationToken) =>
            await turns!.FindAsync(key, fingerprint, cancellationToken) ?? RepeatProblems.StillRunning;

        public async ValueTask DisposeAsync()
        {
            if (end is not null)
            {
                await end();
            }
        }
    }
}
