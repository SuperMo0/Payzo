using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Admin.Audit;

namespace Payzo.Server.Modules.Admin;

internal sealed class AdminDbContext(DbContextOptions<AdminDbContext> options) : DbContext(options)
{
    public const string Schema = "admin";

    public DbSet<AuditedAction> AuditRecords => Set<AuditedAction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new AuditedAction.Configuration());
    }
}
