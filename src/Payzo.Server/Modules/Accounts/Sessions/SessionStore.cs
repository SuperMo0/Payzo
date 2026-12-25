using System.Buffers.Text;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Modules.Notifications.Contracts;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// Keeps sessions in the database for ASP.NET Core's cookies. The browser holds only a random key and the table only
/// the hash of it, so neither a stolen table nor an old cookie signs anybody in. The database is asked on every
/// request, so signing out counts at once on every copy of the server. docs/adr/0003-signing-in.md has the reasons.
/// </summary>
internal sealed class SessionStore(
    IOptions<SessionLifetimes> lifetimes, IDataProtectionProvider encryption, SessionLock sessionLock, SignInLog log, TimeProvider time)
    : ITicketStore
{
    /// <summary>
    /// Holds the hash of one key until the end of the transaction. The database then also shows the session with
    /// exactly that key, for reading only.
    /// </summary>
    public const string KeyHashSetting = "payzo.session_key_hash";

    private const string SessionId = "sid";

    private const string LastUsed = "last_used";

    /// <summary>Where a request keeps the key in its cookie, if it came with one to an endpoint that doesn't ask who it is.</summary>
    private static readonly object CameWith = new();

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
        var hash = HashOf(key);
        var now = time.GetUtcNow();
        NoteUse(ticket, now);

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (unused, longest) = lifetimes.Value.Oldest(now);
        await database.Sessions
            .Where(old => old.LastUsedAt <= unused || old.SignedInAt <= longest)
            .ExecuteDeleteAsync(cancellationToken);
        await database.DeleteUnusedPasskeysAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into accounts.sessions (id, key_hash, ticket, customer_id, signed_in_at, last_used_at, active_at)
            values ({id}, {hash}, {Encryption(id, hash).Protect(ticket)}, {customerId}, {now}, {now}, {sessionLock.Now(id, hash).Value})
            on conflict (id) do update set key_hash = excluded.key_hash, ticket = excluded.ticket, active_at = excluded.active_at
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await SilenceWhoWasHereAsync(database, customerId, httpContext, cancellationToken);
        return key;
    }

    /// <summary>
    /// If somebody else was signed in on this phone until now, what concerns them doesn't come here any more. Their session stays, as
    /// docs/adr/0003-signing-in.md explains, but nobody has its cookie here now.
    /// </summary>
    private static async Task SilenceWhoWasHereAsync(AccountsDbContext database, Guid customerId, HttpContext httpContext, CancellationToken cancellationToken)
    {
        if (httpContext.Items[CameWith] is not string before)
        {
            return;
        }

        var hash = HashOf(before);
        Session? other;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            await database.Database.ExecuteSqlAsync($"select set_config({KeyHashSetting}, {hash}, true)", cancellationToken);
            other = await database.Sessions.AsNoTracking().SingleOrDefaultAsync(session => session.KeyHash == hash && session.CustomerId != customerId, cancellationToken);
        }

        if (other is not null)
        {
            await httpContext.RequestServices.GetRequiredService<INotifiedPhones>().ForgetAsync(other.CustomerId, other.Id, cancellationToken);
        }
    }

    /// <summary>
    /// Finds out whose key this is, and whether that phone is locked. From here on, the request is for that customer.
    /// </summary>
    public async Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        // An endpoint that is open to everybody doesn't ask who it is, unless it says so. So signing in never takes over
        // the session of the cookie that came along: an app on an iPhone's home screen starts with a copy of Safari's.
        var endpoint = httpContext.GetEndpoint()?.Metadata;
        if (endpoint?.GetMetadata<IAuthorizeData>() is null
            || (endpoint.GetMetadata<IAllowAnonymous>() is not null && endpoint.GetMetadata<AsksWhoIsSignedIn>() is null))
        {
            httpContext.Items[CameWith] = key;
            return null;
        }

        var database = httpContext.RequestServices.GetRequiredService<AccountsDbContext>();
        var hash = HashOf(key);
        var now = time.GetUtcNow();
        Session? session;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            await database.Database.ExecuteSqlAsync($"select set_config({KeyHashSetting}, {hash}, true)", cancellationToken);
            session = await database.Sessions.AsNoTracking().SingleOrDefaultAsync(session => session.KeyHash == hash, cancellationToken);
        }

        if (session is null)
        {
            return null;
        }

        var encryption = Encryption(session.Id, hash);
        var ticket = encryption.Unprotect(session.Ticket);
        if (ticket?.Principal.FindFirstValue(ClaimTypes.NameIdentifier) != session.CustomerId.ToString())
        {
            log.ForeignTicket(session.Id);
            return null;
        }

        var (unused, longest) = lifetimes.Value.Oldest(now);
        var lastUsed = LastUseOf(ticket);
        if (lastUsed <= unused || ticket.Properties.IssuedUtc <= longest)
        {
            return null;
        }

        httpContext.RequestServices.GetRequiredService<CurrentCustomer>().Set(session.CustomerId);
        httpContext.RequestServices.GetRequiredService<CurrentSession>().Set(session, sessionLock.IsLocked(session));
        if (lastUsed <= now - NoteUseEvery)
        {
            NoteUse(ticket, now);
            var renewed = encryption.Protect(ticket);
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            await database.Sessions.Where(used => used.KeyHash == hash)
                .ExecuteUpdateAsync(
                    used => used.SetProperty(one => one.LastUsedAt, now).SetProperty(one => one.Ticket, renewed), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return ticket;
    }

    /// <summary>Signs this phone out, and forgets its Face ID and where its notifications go.</summary>
    public async Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        var database = httpContext.RequestServices.GetRequiredService<AccountsDbContext>();
        var hash = HashOf(key);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Sessions.Where(session => session.KeyHash == hash).ExecuteDeleteAsync(cancellationToken);
        await database.DeleteUnusedPasskeysAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var services = httpContext.RequestServices;
        await services.GetRequiredService<INotifiedPhones>().ForgetAsync(services.GetRequiredService<CurrentCustomer>().Id, services.GetRequiredService<CurrentSession>().Id, cancellationToken);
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

    /// <summary>
    /// Encrypts tickets for one row and one key. So nobody without the server's keys can point a session to another
    /// customer, bring a ticket from another row, or put the hash of their own key beside somebody else's ticket.
    /// </summary>
    private TicketDataFormat Encryption(Guid id, string keyHash) => new(encryption.CreateProtector("Payzo.Session", $"{id}", keyHash));

    private static void NoteUse(AuthenticationTicket ticket, DateTimeOffset now) =>
        ticket.Properties.SetString(LastUsed, now.ToString("O", CultureInfo.InvariantCulture));

    private static DateTimeOffset LastUseOf(AuthenticationTicket ticket) =>
        DateTimeOffset.Parse(ticket.Properties.GetString(LastUsed)!, CultureInfo.InvariantCulture);

    private static string HashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
