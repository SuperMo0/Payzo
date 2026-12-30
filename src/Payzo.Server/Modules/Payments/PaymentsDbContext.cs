using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Intents;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Modules.Payments.QrCodes;
using Payzo.Server.Modules.Payments.Repeats;

namespace Payzo.Server.Modules.Payments;

internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public const string Schema = "payments";

    public DbSet<Intent> Intents => Set<Intent>();

    public DbSet<Payment> Payments => Set<Payment>();

    /// <summary>
    /// The payments of one payer. The table shows nobody else's anyway, so this is only for speed, wherever a query doesn't look for
    /// one certain payment. A second policy shows all unfinished ones to <see cref="Carrying.CarryPayments"/>, and because of it
    /// PostgreSQL would read those of everybody, only to leave them out again. With the payer's name in the query it reads theirs.
    /// </summary>
    public IQueryable<Payment> PaymentsOf(Guid payer) => Payments.Where(payment => payment.CustomerId == payer);

    /// <summary>
    /// Those of the same payer that went where this intent would go, as the payer sees it. Whoever has typed the number of an account has paid that account. If it
    /// belongs to somebody whom they also pay by phone, nothing here may tell them: so the two have nothing to do with each other (ADR 0005).
    /// </summary>
    public IQueryable<Payment> ToSameAs(Intent intent) => intent.ToAccountLookup is { } typed
        ? PaymentsOf(intent.CustomerId).Where(payment => payment.ToAccountLookup == typed)
        : PaymentsOf(intent.CustomerId).Where(payment => payment.ToAccountLookup == null && payment.RecipientId == intent.RecipientId);

    /// <summary>Those of a payer that nobody knows the end of, and whose money may not even have left. A settled one isn't one of them.</summary>
    public IQueryable<Payment> UnderwayOf(Guid payer) => PaymentsOf(payer).Where(payment => payment.State == PaymentState.Sending || payment.State == PaymentState.Checking);

    /// <summary>
    /// The payments of one payer are prepared and saved one after the other, on all copies of the server: whoever does either takes a
    /// turn first, which lasts until the transaction ends, and reads the clock after that. So of the same payment twice, the second one
    /// always hears of the first: an intent sees every payment that was saved before it, and any other was approved after the intent
    /// was made.
    /// </summary>
    public Task TakeTurnAsync(Guid payer, CancellationToken cancellationToken) =>
        Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"payment/{payer}"}, 0))", cancellationToken);

    public DbSet<PaymentStep> Steps => Set<PaymentStep>();

    public DbSet<PaymentLine> Lines => Set<PaymentLine>();

    public DbSet<PaymentRecord> Records => Set<PaymentRecord>();

    public DbSet<MoneyBack> MoneyBack => Set<MoneyBack>();

    public DbSet<PaymentReport> Reports => Set<PaymentReport>();

    public DbSet<QrCode> QrCodes => Set<QrCode>();

    public DbSet<FirstResult> FirstResults => Set<FirstResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new Intent.Configuration());
        modelBuilder.ApplyConfiguration(new Payment.Configuration());
        modelBuilder.ApplyConfiguration(new PaymentStep.Configuration());
        modelBuilder.ApplyConfiguration(new PaymentLine.Configuration());
        modelBuilder.ApplyConfiguration(new PaymentRecord.Configuration());
        modelBuilder.ApplyConfiguration(new MoneyBack.Configuration());
        modelBuilder.ApplyConfiguration(new PaymentReport.Configuration());
        modelBuilder.ApplyConfiguration(new QrCode.Configuration());
        modelBuilder.ApplyConfiguration(new FirstResult.Configuration());
    }
}
