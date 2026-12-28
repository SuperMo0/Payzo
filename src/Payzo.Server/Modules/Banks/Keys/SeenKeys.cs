using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Modules.Admin.Contracts;

namespace Payzo.Server.Modules.Banks.Keys;

/// <summary>
/// Writes each key that a bank shows into the audit log, the first time that any copy of the server sees it. So a bank can't say years later that
/// a key was never its own (docs/adr/0010-kept-messages.md).
/// </summary>
internal sealed partial class SeenKeys(IServiceScopeFactory scopes, TimeProvider time, ILogger<SeenKeys> logger)
{
    /// <summary>The last list of each connection that is written down. The same list comes many times, until somebody asks the bank again.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<SecurityKey>> _noted = new();

    /// <summary>
    /// This never throws, because nothing that a bank says may get lost with it. If it doesn't work, the next message of this bank tries again.
    /// </summary>
    /// <param name="connection">The id in the settings.</param>
    /// <param name="keys">Everything that the bank publishes now.</param>
    public async Task NoteAsync(string connection, IReadOnlyList<SecurityKey> keys, CancellationToken cancellationToken)
    {
        if (_noted.TryGetValue(connection, out var before) && ReferenceEquals(before, keys))
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var (database, audit) = (scope.ServiceProvider.GetRequiredService<BanksDbContext>(), scope.ServiceProvider.GetRequiredService<IAuditLog>());
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            foreach (var key in keys.OfType<ECDsaSecurityKey>()) // no other kind checks a message
            {
                var fingerprint = new AuditFingerprint(key.ComputeJwkThumbprint());
                var isNew = await database.Database.ExecuteSqlAsync(
                    $"insert into banks.seen_keys (connection, fingerprint, seen_at) values ({connection}, {fingerprint.ToString()}, {time.GetUtcNow()}) on conflict do nothing",
                    cancellationToken) == 1;
                if (isNew || keys.Count > 0)
                {
                    await audit.AddAsync(
                        database.Database, new(AuditActor.Payzo, PaymentId: null, LedgerEntryId: null, new AuditDetails.BankKeySeen(new(connection), fingerprint)), cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            _noted[connection] = keys;
        }
        catch (Exception error)
        {
            NotNoted(connection, error);
        }
    }

    [LoggerMessage(LogLevel.Error, "The keys that {Connection} shows couldn't be written into the audit log. The next message of this bank tries it again.")]
    private partial void NotNoted(string connection, Exception error);
}
