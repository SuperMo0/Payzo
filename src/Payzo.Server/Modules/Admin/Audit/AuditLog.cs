using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Payzo.Server.Modules.Admin.Contracts;

namespace Payzo.Server.Modules.Admin.Audit;

internal sealed class AuditLog(TimeProvider time) : IAuditLog
{
    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    public async Task AddAsync(DatabaseFacade transaction, AuditRecord record, CancellationToken cancellationToken)
    {
        if (transaction.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A record belongs into the transaction of what it describes.");
        }

        await transaction.ExecuteSqlAsync(
            $"""
            insert into admin.audit_records (id, at, who, what, payment_id, ledger_entry_id, details)
            values ({Guid.CreateVersion7()}, {time.GetUtcNow()}, {record.Who.ToString()}, {record.Details.What.ToString()}, {record.PaymentId}, {record.LedgerEntryId}, {JsonSerializer.Serialize(record.Details, record.Details.GetType(), Format)})
            """,
            cancellationToken);
    }
}
