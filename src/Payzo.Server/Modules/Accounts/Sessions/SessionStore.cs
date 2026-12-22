using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// Keeps sessions in the database for ASP.NET Core's cookies. The browser holds only a random key and the table only
/// the hash of it, so neither a stolen table nor an old cookie signs anybody in. The database is asked on every
/// request, so signing out counts at once on every copy of the server. docs/adr/0003-signing-in.md has the reasons.
/// </summary>
internal sealed class SessionStore(IOptions<SessionLifetimes> lifetimes, TimeProvider time) : ITicketStore
{
    /// <summary>
    /// Holds the hash of one key until the end of the transaction. The database then also shows the session with
    /// exactly that key, for reading only.
    /// </summary>
    public const string KeyHashSetting = "payzo.session_key_hash";

    private const string SessionId = "sid";

    /// <summary>Often enough to count days without use, and rare enough to cost nothing.</summary>
    private static readonly TimeSpan NoteUseEvery = TimeSpan.FromHours(1);

    /// <summary>
    /// Signs the current customer in, always with a new key, so one from before is worth nothing. Doing it again with
    /// the same session id, because the answer got lost, replaces the key and opens no second session.
    /// </summary>
    public async Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        var database = httpContext.RequestServices.GetRequiredService<AccountsDbContext>();
        var customerId = httpContext.RequestServices.GetRequiredService<CurrentCustomer>().Id;
        var id = Guid.Parse(ticket.Principal.FindFirstValue(SessionId)!);
        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (unused, longest) = Oldest(now);
        await database.Sessions
            .Where(old => old.LastUsedAt <= unused || old.SignedInAt <= longest)
            .ExecuteDeleteAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into accounts.sessions (id, key_hash, customer_id, signed_in_at, last_used_at)
            values ({id}, {HashOf(key)}, {customerId}, {now}, {now})
            on conflict (id) do update set key_hash = excluded.key_hash
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return key;
    }

    /// <summary>Finds out whose key this is. From here on, the request is for that customer.</summary>
    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        // An endpoint that is open to everybody doesn't ask who it is, unless it says so. So signing in never takes over
        // the session of the cookie that came along: an app on an iPhone's home screen starts with a copy of Safari's.
        var endpoint = httpContext.GetEndpoint()?.Metadata;
        if (endpoint?.GetMetadata<IAuthorizeData>() is null
            || (endpoint.GetMetadata<IAllowAnonymous>() is not null && endpoint.GetMetadata<AsksWhoIsSignedIn>() is null))
        {
            return null;
        }

        var database = httpContext.RequestServices.GetRequiredService<AccountsDbContext>();
        var hash = HashOf(key);
        var now = time.GetUtcNow();
        Session? session;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            var (unused, longest) = Oldest(now);
            await database.Database.ExecuteSqlAsync($"select set_config({KeyHashSetting}, {hash}, true)", cancellationToken);
            session = await database.Sessions.AsNoTracking().SingleOrDefaultAsync(
                session => session.KeyHash == hash && session.LastUsedAt > unused && session.SignedInAt > longest, cancellationToken);
        }

        if (session is null)
        {
            return null;
        }

        httpContext.RequestServices.GetRequiredService<CurrentCustomer>().Set(session.CustomerId);
        if (session.LastUsedAt <= now - NoteUseEvery)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await database.Sessions.Where(used => used.KeyHash == hash)
                .ExecuteUpdateAsync(used => used.SetProperty(one => one.LastUsedAt, now), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return new(Person(session.CustomerId, session.Id), IdentityConstants.ApplicationScheme);
    }

    /// <summary>Signs this phone out.</summary>
    public async Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        var database = httpContext.RequestServices.GetRequiredService<AccountsDbContext>();
        var hash = HashOf(key);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Sessions.Where(session => session.KeyHash == hash).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>What a session says about whoever uses it: two ids, and nothing about the person.</summary>
    public static ClaimsPrincipal Person(Guid customerId, Guid sessionId) => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, customerId.ToString()), new(SessionId, sessionId.ToString())],
        IdentityConstants.ApplicationScheme));

    // The cookie never changes (SlidingExpiration is off), and nobody calls the store without a request.
    public Task RenewAsync(string key, AuthenticationTicket ticket) => throw new NotSupportedException();

    public Task<string> StoreAsync(AuthenticationTicket ticket) => throw new NotSupportedException();

    public Task<AuthenticationTicket?> RetrieveAsync(string key) => throw new NotSupportedException();

    public Task RemoveAsync(string key) => throw new NotSupportedException();

    /// <summary>A session is over if it was last used, or began, at these times or before.</summary>
    private (DateTimeOffset Unused, DateTimeOffset Longest) Oldest(DateTimeOffset now) =>
        (now - lifetimes.Value.Unused, now - lifetimes.Value.Longest);

    private static string HashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
