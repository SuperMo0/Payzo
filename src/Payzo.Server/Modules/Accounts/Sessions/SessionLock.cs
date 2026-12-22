using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// Locks a phone that nobody has used for five minutes. The server decides this, from a time that it wrote down itself,
/// so an app that ignores its lock screen gets nothing. docs/adr/0003-signing-in.md says what counts as use.
/// </summary>
internal sealed class SessionLock(PersonalDataEncryption encryption, SignInLog log, TimeProvider time)
{
    /// <summary>The app has the same number (<c>shared/lock.ts</c>), to hide what is on its screen in time.</summary>
    private static readonly TimeSpan After = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How far the clocks of two copies of the server may be apart. A time that is further ahead comes from a clock that is
    /// wrong, and would keep a phone open for that long.
    /// </summary>
    private static readonly TimeSpan ClocksDiffer = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The text for <see cref="Session.ActiveAt"/> that says "now". It fits only this session and this key, because whoever
    /// can write to the database could otherwise open a locked phone.
    /// </summary>
    public EncryptedText Now(Guid session, string keyHash) =>
        encryption.Encrypt(time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture), Place(session, keyHash));

    /// <summary>Whatever isn't a time from this server counts as "long ago".</summary>
    public bool IsLocked(Session session)
    {
        if (session.ActiveAt is not { } activeAt)
        {
            return true;
        }

        try
        {
            var last = encryption.Decrypt(activeAt, Place(session.Id, session.KeyHash));
            var unused = time.GetUtcNow() - DateTimeOffset.Parse(last, CultureInfo.InvariantCulture);
            return unused >= After || unused < -ClocksDiffer;
        }
        catch (CryptographicException)
        {
            log.ForeignActivity(session.Id);
            return true;
        }
    }

    /// <summary>Opens this phone again, for the person who has just shown that it is them.</summary>
    public Task UnlockAsync(Approval approval, AccountsDbContext database, CurrentSession session, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.Unlock);
        return WriteNowAsync(database, session, cancellationToken);
    }

    /// <summary>Somebody uses this phone. It never opens one that is locked.</summary>
    public Task NoteActivityAsync(AccountsDbContext database, CurrentSession session, CancellationToken cancellationToken) =>
        session.IsLocked
            ? throw new InvalidOperationException("A locked phone needs a PIN or a passkey.")
            : WriteNowAsync(database, session, cancellationToken);

    private async Task WriteNowAsync(AccountsDbContext database, CurrentSession session, CancellationToken cancellationToken)
    {
        var (id, keyHash, now) = (session.Id, session.KeyHash, Now(session.Id, session.KeyHash));
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Sessions.Where(one => one.Id == id && one.KeyHash == keyHash)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.ActiveAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static string Place(Guid session, string keyHash) => $"accounts.sessions.active_at/{session}/{keyHash}";
}

/// <summary>Put this on an endpoint that has to answer while the phone is locked. It must say nothing about the person.</summary>
internal sealed class WorksWhileLocked;

/// <summary>Part of what every endpoint for signed-in people asks for, in every module.</summary>
internal sealed class IsUnlocked : IAuthorizationRequirement;

internal sealed class IsUnlockedHandler(CurrentSession session) : AuthorizationHandler<IsUnlocked>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, IsUnlocked requirement)
    {
        if (!session.IsLocked || (context.Resource as HttpContext)?.GetEndpoint()?.Metadata.GetMetadata<WorksWhileLocked>() is not null)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Tells the app why it was refused, so that it shows its lock screen.</summary>
internal sealed class LockedAnswer : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _usual = new();

    public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult) =>
        authorizeResult.AuthorizationFailure?.FailedRequirements.OfType<IsUnlocked>().Any() is true
            ? AccountProblems.Locked.ExecuteAsync(context)
            : _usual.HandleAsync(next, context, policy, authorizeResult);
}
