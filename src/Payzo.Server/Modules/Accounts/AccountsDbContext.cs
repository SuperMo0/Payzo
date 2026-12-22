using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.Welcome;

namespace Payzo.Server.Modules.Accounts;

internal sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public const string Schema = "accounts";

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Passkey> Passkeys => Set<Passkey>();

    public DbSet<SentMessage> SentMessages => Set<SentMessage>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<WelcomeMessage> WelcomeMessages => Set<WelcomeMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new Customer.Configuration());
        modelBuilder.ApplyConfiguration(new Passkey.Configuration());
        modelBuilder.ApplyConfiguration(new SentMessage.Configuration());
        modelBuilder.ApplyConfiguration(new Session.Configuration());
        modelBuilder.ApplyConfiguration(new WelcomeMessage.Configuration());
    }
}
