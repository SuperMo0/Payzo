using BankGateway.Messages;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BankGateway.Database;

/// <summary>
/// What the gateway remembers: its partners, what people agreed to, the tokens it gave out, the payments that partners
/// ordered, and for a few minutes the answers it gave. It holds no copy of the bank's books.
/// </summary>
public sealed class GatewayDbContext(DbContextOptions<GatewayDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    internal const string Schema = "gateway";

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    internal DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();

    internal DbSet<GivenAnswer> GivenAnswers => Set<GivenAnswer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.UseOpenIddict<Guid>();

        var order = modelBuilder.Entity<PaymentOrder>().ToTable("payment_orders");
        order.HasKey(one => new { one.Partner, one.Reference });
        order.Property(one => one.Reference).HasMaxLength(35);
        order.Property(one => one.OpenCalls).HasDefaultValue(0);
        order.Property(one => one.WasBooked).HasDefaultValue(false);
        order.Property(one => one.HasArrived).HasDefaultValue(false);
        order.Property(one => one.CameBack).HasDefaultValue(false);

        var answer = modelBuilder.Entity<GivenAnswer>().ToTable("given_answers");
        answer.HasKey(one => new { one.Partner, one.QuestionId });
        answer.HasIndex(one => one.ForgetAt);
    }
}
