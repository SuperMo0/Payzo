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
    /// <summary>
    /// How many one copy of the server takes at a time. It tells the banks about all of them together, so a silent bank takes
    /// as long for twenty as for one.
    /// </summary>
    private const int MostAtOnce = 20;

    /// <summary>After so many tries the wait is an hour, and grows no more.</summary>
    private const int MostTries = 6;

    /// <summary>In days. A permission ends by itself after a year (ADR 0004), and then there is nothing left to give back.</summary>
    private const int LongestPermission = 365;

    /// <summary>How long a bank has to answer when nobody waits for it. It is far less than the shortest wait between two tries.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Notes one in the transaction in which Payzo stops using it, so that neither happens without the other. Whoever calls
    /// this saves it, and calls <see cref="GiveBackAsync"/> afterwards.
    /// </summary>
    public UnusedPermission Add(string bank, string access)
    {
        var (id, now) = (Guid.NewGuid(), time.GetUtcNow());
        var permission = new UnusedPermission
        {
            Id = id,
            Bank = bank,
            Access = encryption.Encrypt(access, Place(id, bank)),
            UnusedSince = DateOnly.FromDateTime(now.UtcDateTime),
            Tries = 0,
            // If the bank doesn't answer now: in one or two minutes, and not to the second.
            TryAt = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset) + (2 * GiveBackLater.Every),
        };
        database.Add(permission);
        return permission;
    }

    /// <summary>
    /// Notes one at the moment in which a bank gives it, when nobody knows yet whether it will be used. Whoever uses it takes
    /// it out again (<see cref="TakeOutAsync"/>). So it goes back whatever happens in between, also if this server stops.
    /// </summary>
    public async Task<UnusedPermission> KeepAsync(string bank, string access)
    {
        try
        {
            await using var transaction = await database.Database.BeginTransactionAsync();
            var permission = Add(bank, access);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();
            return permission;
        }
        catch
        {
            // Nothing remembers it, so this is the only chance.
            await TellBankAsync(bank, access);
            throw;
        }
    }

    /// <summary>Takes one out in the transaction in which it gets into use.</summary>
    /// <returns>
    /// False if it has waited for so long that somebody has begun to give it back. Then it is worth nothing any more.
    /// </returns>
    public async Task<bool> TakeOutAsync(UnusedPermission permission, CancellationToken cancellationToken) =>
        await database.UnusedPermissions.Where(one => one.Id == permission.Id && one.Tries == 0).ExecuteDeleteAsync(cancellationToken) == 1;

    /// <summary>
    /// Tells the bank while a person waits, and forgets the permission once the bank has heard it. Otherwise it stays for the
    /// next try.
    /// </summary>
    public async Task GiveBackAsync(UnusedPermission permission)
    {
        if (await TellBankAsync(permission))
        {
            await ForgetAsync([permission.Id]);
        }
    }

    /// <summary>
    /// Tries those again whose time has come: one minute after the last try, then two, and so on, at most an hour. That is
    /// noted first, so that another copy of the server leaves them alone meanwhile, and nobody waits for a bank inside of a
    /// transaction. If this copy stops in the middle, they come again.
    /// </summary>
    public async Task GiveBackDueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var oldest = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-LongestPermission);
        List<UnusedPermission> due;
        await using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken))
        {
            if (await database.UnusedPermissions.Where(one => one.UnusedSince < oldest).ExecuteDeleteAsync(cancellationToken) is var forgotten and > 0)
            {
                Forgotten(forgotten);
            }

            due = await database.UnusedPermissions.FromSql(
                $"""
                update banks.unused_permissions
                set tries = least(tries + 1, {MostTries}), try_at = {now} + least(power(2, tries), 60) * interval '1 minute'
                where id in (
                  select id from banks.unused_permissions where try_at <= {now} order by try_at limit {MostAtOnce} for update skip locked)
                returning *
                """).AsNoTracking().ToListAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var told = await Task.WhenAll(due.Select(async one => (one.Id, HasHeard: await TellBankAsync(one, Patience, cancellationToken))));
        await ForgetAsync([.. told.Where(one => one.HasHeard).Select(one => one.Id)]);
    }

    private async Task<bool> TellBankAsync(UnusedPermission permission, TimeSpan? patience = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await TellBankAsync(permission.Bank, encryption.Decrypt(permission.Access, Place(permission.Id, permission.Bank)), patience, cancellationToken);
        }
        catch (CryptographicException)
        {
            NotOurs(permission.Id);
            return false;
        }
    }

    /// <returns>Whether the bank has heard it. Not if Payzo doesn't reach this bank now.</returns>
    private async Task<bool> TellBankAsync(string bank, string access, TimeSpan? patience = null, CancellationToken cancellationToken = default) =>
        banks.Find(bank) is { Connection: var connection } && await connection.TryGiveBackAsync(access, logger, patience, cancellationToken);

    /// <summary>From here on, nothing looks at a cancellation token: the bank has done its part, so Payzo does too.</summary>
    private async Task ForgetAsync(Guid[] ids)
    {
        if (ids is [])
        {
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(CancellationToken.None);
        await database.UnusedPermissions.Where(one => ids.Contains(one.Id)).ExecuteDeleteAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    private static string Place(Guid id, string bank) => $"banks.unused_permissions.access/{id}/{bank}";

    [LoggerMessage(LogLevel.Error, "The unused permission {PermissionId} can't be read, so it isn't given back. Somebody added or changed it in the database.")]
    private partial void NotOurs(Guid permissionId);

    [LoggerMessage(LogLevel.Error, "{Count} permissions were never given back, because their bank didn't answer for a year. They have ended by themselves.")]
    private partial void Forgotten(int count);
}
