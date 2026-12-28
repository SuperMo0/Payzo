using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Banks.Keeping;
using Payzo.Server.Modules.Banks.Keys;
using Payzo.Server.Modules.Banks.Linking;

namespace Payzo.Server.Modules.Banks;

internal sealed class BanksDbContext(DbContextOptions<BanksDbContext> options) : DbContext(options)
{
    public const string Schema = "banks";

    public DbSet<LinkedAccount> LinkedAccounts => Set<LinkedAccount>();

    public DbSet<ReceivingAccount> ReceivingAccounts => Set<ReceivingAccount>();

    public DbSet<UnusedPermission> UnusedPermissions => Set<UnusedPermission>();

    public DbSet<BankCustomer> BankCustomers => Set<BankCustomer>();

    public DbSet<KeptMessage> KeptMessages => Set<KeptMessage>();

    public DbSet<SeenKey> SeenKeys => Set<SeenKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new LinkedAccount.Configuration());
        modelBuilder.ApplyConfiguration(new ReceivingAccount.Configuration());
        modelBuilder.ApplyConfiguration(new UnusedPermission.Configuration());
        modelBuilder.ApplyConfiguration(new BankCustomer.Configuration());
        modelBuilder.ApplyConfiguration(new KeptMessage.Configuration());
        modelBuilder.ApplyConfiguration(new SeenKey.Configuration());
    }
}
