using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>What the app needs to call the API as the signed-in customer.</summary>
/// <param name="AccessToken">Goes into the <c>Authorization</c> header of each request, after "Bearer ".</param>
/// <param name="ExpiresInSeconds">When the app has to renew it.</param>
internal sealed record SessionResponse(string AccessToken, int ExpiresInSeconds);

/// <summary>A new longer-lived token, for the cookie.</summary>
internal sealed record NewSessionToken(Guid SessionId, string Cookie, TimeSpan Lifetime);

/// <summary>
/// Keeps people signed in with a longer-lived token in a cookie, which changes on every use. If one is used
/// after a newer one was, two people have it, and one of them stole it: that session ends. An honest phone
/// whose answer got lost, or with two tabs, isn't signed out by that. docs/adr/0003-signing-in.md has the rule
/// and what it costs.
/// </summary>
internal sealed partial class CustomerSessions(
    AccountsDbContext database,
    CurrentCustomer customer,
    AccessTokens accessTokens,
    IOptions<SessionLifetimes> lifetimes,
    TimeProvider time,
    ILogger<CustomerSessions> logger)
{
    public const string Cookie = "__Host-payzo-session";

    /// <summary>A request that was sent before the newer token was used may arrive a little after it.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Signs the current customer in on one more phone, inside the caller's transaction. Doing it again with
    /// the same id gives that phone another token, and opens no second session.
    /// </summary>
    public async Task<NewSessionToken> OpenAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await database.Sessions
            .Where(old => old.LastUsedAt <= now - lifetimes.Value.Unused || old.SignedInAt <= now - lifetimes.Value.Longest)
            .ExecuteDeleteAsync(cancellationToken);

        var session = await database.Sessions.SingleOrDefaultAsync(session => session.Id == id, cancellationToken);
        if (session is null)
        {
            session = new() { Id = id, CustomerId = customer.Id, SignedInAt = now, LastUsedAt = now };
            database.Add(session);
        }

        var token = AddToken(session, generation: 0);
        await database.SaveChangesAsync(cancellationToken);
        return token;
    }

    /// <summary>Swaps the token in the cookie for a new one. Answers null if it isn't good any more.</summary>
    public async Task<NewSessionToken?> RenewAsync(string cookie, CancellationToken cancellationToken)
    {
        if (!TryRead(cookie, out var sessionId, out var hash))
        {
            return null;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(sessionId, cancellationToken) is not { } session)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var token = await TokenAsync(session, hash, cancellationToken);
        var isOldToken = token is null || token.RetiredAt + Grace < now;
        if (isOldToken || EndOf(session) <= now)
        {
            if (isOldToken)
            {
                LogOldToken(session.Id);
            }

            database.Remove(session);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        // This token arrived, so nobody needs those before it any more, nor the others that were made with it.
        var tokens = database.SessionTokens.Where(other => other.SessionId == session.Id);
        await tokens.Where(other => other.RetiredAt < now - Grace).ExecuteDeleteAsync(cancellationToken);
        await tokens
            .Where(other => other.Generation <= token!.Generation && other.Hash != token.Hash && other.RetiredAt == null)
            .ExecuteUpdateAsync(others => others.SetProperty(other => other.RetiredAt, now), cancellationToken);

        session.LastUsedAt = now;
        var next = AddToken(session, token!.Generation + 1);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return next;
    }

    /// <summary>Signs out the phone that has this cookie.</summary>
    public async Task EndAsync(string cookie, CancellationToken cancellationToken)
    {
        if (!TryRead(cookie, out var sessionId, out var hash))
        {
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await LockAsync(sessionId, cancellationToken) is { } session
            && await TokenAsync(session, hash, cancellationToken) is not null)
        {
            database.Remove(session);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>Puts the token in its cookie, and answers what the app needs. Only after the commit.</summary>
    public SessionResponse Answer(HttpResponse response, NewSessionToken token)
    {
        HostCookies.Set(response, Cookie, token.Cookie, token.Lifetime);
        return new(accessTokens.Create(customer.Id, token.SessionId), (int)AccessTokens.Lifetime.TotalSeconds);
    }

    /// <summary>
    /// The cookie says whose session it is, and the database then shows the rows of that customer alone. That is
    /// only a claim: nothing may be done with them before the token has proven it.
    /// </summary>
    private bool TryRead(string cookie, out Guid sessionId, out byte[] hash)
    {
        sessionId = default;
        hash = [];
        if (cookie.Split('.') is not [var customerPart, var sessionPart, var secret]
            || !Guid.TryParse(customerPart, out var customerId)
            || !Guid.TryParse(sessionPart, out sessionId))
        {
            return false;
        }

        customer.Set(customerId);
        hash = HashOf(secret);
        return true;
    }

    /// <summary>Requests with the same cookie take turns, until the transaction ends.</summary>
    private Task<Session?> LockAsync(Guid id, CancellationToken cancellationToken) =>
        database.Sessions
            .FromSql($"select * from accounts.sessions where id = {id} for update")
            .SingleOrDefaultAsync(cancellationToken);

    private Task<SessionToken?> TokenAsync(Session session, byte[] hash, CancellationToken cancellationToken) =>
        database.SessionTokens.SingleOrDefaultAsync(
            token => token.SessionId == session.Id && token.Hash == hash, cancellationToken);

    private NewSessionToken AddToken(Session session, int generation)
    {
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        database.Add(new SessionToken
        {
            Hash = HashOf(secret),
            SessionId = session.Id,
            CustomerId = session.CustomerId,
            Generation = generation,
        });
        return new(session.Id, $"{session.CustomerId:N}.{session.Id:N}.{secret}", EndOf(session) - time.GetUtcNow());
    }

    /// <summary>When this phone has to sign in again, if it isn't used before.</summary>
    private DateTimeOffset EndOf(Session session)
    {
        var unused = session.LastUsedAt + lifetimes.Value.Unused;
        var latest = session.SignedInAt + lifetimes.Value.Longest;
        return unused < latest ? unused : latest;
    }

    private static byte[] HashOf(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    [LoggerMessage(LogLevel.Warning, "Session {SessionId} is over: somebody used a token that a newer one had replaced.")]
    private partial void LogOldToken(Guid sessionId);
}
