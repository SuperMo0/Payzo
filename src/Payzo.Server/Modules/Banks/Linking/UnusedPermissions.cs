using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// Gives permissions back to banks (RFC 7009), at once or as soon as the bank answers. Until then each waits in the
/// database, encrypted for its row. So one that somebody copied there from a linked account ends nothing.
/// </summary>
internal sealed partial class UnusedPermissions(
    BanksDbContext database, BankConnections banks, PersonalDataEncryption encryption, TimeProvider time, ILogger<UnusedPermissions> logger)
{
    /// <summary>How many one copy of the server takes at a time.</summary>
    private const int MostAtOnce = 20;

    /// <summary>How long a bank has to answer when nobody waits for it.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>A permission ends by itself after a year (ADR 0004). After that there is nothing left to give back.</summary>
    private static readonly TimeSpan LongestPermission = TimeSpan.FromDays(365);

    /// <summary>
    /// Notes one in the transaction in which Payzo stops using it, so that neither happens without the other. Whoever calls
    /// this saves it, and calls <see cref="GiveBackAsync"/> afterwards.
    /// </summary>
    public UnusedPermission Add(string bank, string access)
    {
        var (id, now) = (Guid.CreateVersion7(), time.GetUtcNow());
        var permission = new UnusedPermission
        {
            Id = id,
            Bank = bank,
            Access = encryption.Encrypt(access, Place(id, bank)),
            UnusedSince = now,
            TryAt = now + GiveBackLater.Every, // if the bank doesn't answer now
        };
        database.Add(permission);
        return permission;
    }

    /// <summary>Tells the bank, and forgets the permission once the bank has heard it. Otherwise it stays for the next try.</summary>
    /// <param name="patience">How long the bank has to answer. Leave it out while a person waits.</param>
    public async Task GiveBackAsync(UnusedPermission permission, TimeSpan? patience = null)
    {
        if (banks.Find(permission.Bank) is not { Connection: var connection })
        {
            return; // Payzo doesn't reach this bank now
        }

        string access;
        try
        {
            access = encryption.Decrypt(permission.Access, Place(permission.Id, permission.Bank));
        }
        catch (CryptographicException)
        {
            NotOurs(permission.Id);
            await using var gone = await database.Database.BeginTransactionAsync();
            await database.UnusedPermissions.Where(one => one.Id == permission.Id).ExecuteDeleteAsync();
            await gone.CommitAsync();
            return;
        }

        if (await connection.TryGiveBackAsync(access, logger, patience))
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            await database.UnusedPermissions.Where(one => one.Id == permission.Id).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        }
    }

    /// <summary>
    /// Tries those again whose time has come. Each then waits as long again as it has waited already, at most an hour. That
    /// is noted first, so that another copy of the server leaves them alone meanwhile, and nobody waits for a bank inside of
    /// a transaction. If this copy stops in the middle, they come again.
    /// </summary>
    public async Task GiveBackDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var tooOld = now - LongestPermission;
        List<UnusedPermission> due;
        await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
        {
            if (await database.UnusedPermissions.Where(one => one.UnusedSince < tooOld.AddYears(-9)).ExecuteDeleteAsync(cancellationToken) is var forgotten and > 0)
            {
                Forgotten(forgotten);
            }

            due = await database.UnusedPermissions.FromSql(
                $"""
                update banks.unused_permissions
                set try_at = {now} + least(greatest({now} - unused_since, interval '1 minute'), interval '1 hour')
                where id in (
                  select id from banks.unused_permissions where try_at <= {now} order by try_at limit {MostAtOnce} for update skip locked)
                returning *
                """).AsNoTracking().ToListAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        foreach (var permission in due)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return; // this copy stops, and the others go on with the rest later
            }

            await GiveBackAsync(permission, Patience);
        }
    }

    private static string Place(Guid id, string bank) => $"banks.unused_permissions.access/{id}/{bank}";

    [LoggerMessage(LogLevel.Error, "The unused permission {PermissionId} can't be read, so it isn't given back. Somebody added or changed it in the database.")]
    private partial void NotOurs(Guid permissionId);

    [LoggerMessage(LogLevel.Error, "{Count} permissions were never given back, because their bank didn't answer for a year. They have ended by themselves.")]
    private partial void Forgotten(int count);
}
