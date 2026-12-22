using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Security;

/// <summary>
/// The keys that Data Protection makes, for all copies of the server. The certificates in <see cref="Keys"/> open
/// them. Never delete one: what it encrypted is lost then.
/// </summary>
internal sealed class SecurityDbContext(DbContextOptions<SecurityDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public const string Schema = "security";

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.HasDefaultSchema(Schema);
}
