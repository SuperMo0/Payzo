using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// The worker asks this too, and may read only four columns of the table. So this can't open what is encrypted, as
/// <see cref="SessionStore"/> does before it lets somebody in. Nothing here lets anybody in.
/// </summary>
internal sealed class SignedInPhones(AccountsDbContext database, IOptions<SessionLifetimes> lifetimes, TimeProvider time) : ISignedInPhones
{
    public async Task<IReadOnlyCollection<Guid>> FindAsync(CancellationToken cancellationToken)
    {
        var (unused, longest) = lifetimes.Value.Oldest(time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Sessions.Where(session => session.LastUsedAt > unused && session.SignedInAt > longest).Select(session => session.Id).ToListAsync(cancellationToken);
    }
}
