using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Payzo.Server.Database;

/// <summary>
/// The time that people in Syria read on their clocks. PostgreSQL knows it, also if Syria changes its clocks again. The image that Payzo runs in
/// has no time zones, so .NET would find them on a developer's computer and not there.
/// </summary>
internal static class DamascusTime
{
    public const string Zone = "Asia/Damascus";

    /// <param name="database">In a transaction.</param>
    /// <param name="at">Any moment.</param>
    public static Task<DateTime> InDamascusAsync(this DatabaseFacade database, DateTimeOffset at, CancellationToken cancellationToken) =>
        database.SqlQuery<DateTime>($"select {at.ToUniversalTime()} at time zone {Zone} as \"Value\"").SingleAsync(cancellationToken);
}
