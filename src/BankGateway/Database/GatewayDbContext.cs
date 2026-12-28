using BankGateway.Messages;
using BankGateway.News;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BankGateway.Database;

/// <summary>
/// What the gateway remembers: its partners, what people agreed to, the tokens it gave out, the payments that partners
/// ordered, for a few minutes the answers it gave, and for two weeks what it told partners by itself. It holds no copy of the bank's books.
/// </summary>
public sealed class GatewayDbContext(DbContextOptions<GatewayDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    internal const string Schema = "gateway";

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    internal DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();

    internal DbSet<GivenAnswer> GivenAnswers => Set<GivenAnswer>();

    internal DbSet<NewsItem> News => Set<NewsItem>();

    internal DbSet<DayLook> DayLooks => Set<DayLook>();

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
        // Only of the few that somebody has to look at, because the others stay for good.
        order.HasIndex(one => one.LookAt).HasFilter("look_at is not null");

        var answer = modelBuilder.Entity<GivenAnswer>().ToTable("given_answers");
        answer.HasKey(one => new { one.Partner, one.QuestionId });
        answer.HasIndex(one => one.ForgetAt);

        var news = modelBuilder.Entity<NewsItem>().ToTable("news");
        news.Property(one => one.Id).ValueGeneratedNever();
        news.Property(one => one.Reference).HasMaxLength(35);
        news.Property(one => one.Tries).HasDefaultValue(0);
        news.HasIndex(one => new { one.Partner, one.Reference, one.Topic }).IsUnique();
        news.HasIndex(one => new { one.Partner, one.TryAt }).HasFilter("try_at is not null");
        news.HasIndex(one => one.NotedAt);

        modelBuilder.Entity<DayLook>().ToTable("day_looks").HasKey(one => one.Bank);
    }
}
