using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Admin.Audit;

/// <summary>One row of the audit log. The chain that shows when somebody changed one comes with the staff dashboard (#45).</summary>
internal sealed class AuditedAction
{
    public required Guid Id { get; init; }

    public required DateTimeOffset At { get; init; }

    public required string Who { get; init; }

    public required string What { get; init; }

    public required Guid? PaymentId { get; init; }

    public required Guid? LedgerEntryId { get; init; }

    /// <summary>JSON, as text: the chain is made from exactly what is stored, and <c>jsonb</c> would write it differently.</summary>
    public required string Details { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<AuditedAction>
    {
        public void Configure(EntityTypeBuilder<AuditedAction> builder)
        {
            builder.ToTable("audit_records");
            builder.Property(action => action.Id).ValueGeneratedNever();
            builder.HasIndex(action => action.PaymentId);
            builder.HasIndex(action => action.LedgerEntryId).IsUnique();
        }
    }
}
