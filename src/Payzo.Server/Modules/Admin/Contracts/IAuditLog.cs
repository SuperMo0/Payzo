using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Payzo.Server.Modules.Admin.Contracts;

/// <summary>
/// Writes down who did what, for good. A record is saved in the same transaction as what it describes, so there is never
/// one without the other (docs/adr/0006-audit-log.md).
/// </summary>
internal interface IAuditLog
{
    /// <param name="transaction">The database of the module that does the thing. It has to be inside a transaction.</param>
    /// <param name="record">What happened.</param>
    Task AddAsync(DatabaseFacade transaction, AuditRecord record, CancellationToken cancellationToken);
}

/// <param name="Who">Whoever decided it.</param>
/// <param name="What">A fixed name for it, such as <c>payment-approved</c>.</param>
/// <param name="PaymentId">The payment that it is about, if there is one.</param>
/// <param name="LedgerEntryId">The entry in the ledger whose lines <paramref name="Details"/> repeats.</param>
/// <param name="Details">Ids, amounts and reasons. Never a name, a number of a person or an account, or free text.</param>
internal sealed record AuditRecord(AuditActor Who, string What, Guid? PaymentId, Guid? LedgerEntryId, object Details);

/// <summary>Who did something: a customer, or Payzo by itself.</summary>
internal readonly record struct AuditActor
{
    private readonly string _name;

    private AuditActor(string name) => _name = name;

    /// <summary>The server, for example when it heard from a bank.</summary>
    public static AuditActor Payzo { get; } = new("payzo");

    public static AuditActor Customer(Guid id) => new($"customer/{id}");

    public override string ToString() => _name;
}
