using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Ledger;

internal sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options) : DbContext(options)
{
    public const string Schema = "ledger";

    public DbSet<Entry> Entries => Set<Entry>();

    public DbSet<Line> Lines => Set<Line>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new Entry.Configuration());
        modelBuilder.ApplyConfiguration(new Line.Configuration());
    }
}
