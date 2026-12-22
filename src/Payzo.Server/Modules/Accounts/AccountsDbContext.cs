using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Accounts.Welcome;

namespace Payzo.Server.Modules.Accounts;

internal sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public const string Schema = "accounts";

    public DbSet<WelcomeMessage> WelcomeMessages => Set<WelcomeMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new WelcomeMessage.Configuration());
    }
}
