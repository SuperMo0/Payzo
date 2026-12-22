using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Accounts.Passkeys;

internal static class UnusedPasskeys
{
    /// <summary>
    /// Forgets the current customer's passkeys that none of their phones uses any more. Call it in the transaction that
    /// ends a session or changes its passkey.
    /// </summary>
    public static Task<int> DeleteUnusedPasskeysAsync(this AccountsDbContext database, CancellationToken cancellationToken) =>
        database.Passkeys
            .Where(passkey => !database.Sessions.Any(session => session.PasskeyId == passkey.Id))
            .ExecuteDeleteAsync(cancellationToken);
}
