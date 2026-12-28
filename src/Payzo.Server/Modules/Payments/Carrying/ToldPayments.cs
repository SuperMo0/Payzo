using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Modules.Payments.Paying;

namespace Payzo.Server.Modules.Payments.Carrying;

internal sealed class ToldPayments(PaymentsDbContext database, IServiceScopeFactory scopes, PaymentSignal signal) : IToldPayments
{
    /// <summary>
    /// Shows this transaction the one payment with exactly this UETR, whoever it belongs to, for reading only (the policy <c>by_reference</c>).
    /// Nothing but its id and its payer is read that way. Everything else is done in a scope for the payer.
    /// </summary>
    public const string UetrSetting = "payzo.payment_uetr";

    public async Task<ToldPayment?> FindAsync(Guid uetr, CancellationToken cancellationToken)
    {
        if (await FindRowAsync(uetr, cancellationToken) is not var (id, payer))
        {
            return null;
        }

        await using var payers = scopes.CreateScopeFor(payer);
        var payments = payers.ServiceProvider.GetRequiredService<PaymentStore>();
        var row = await payments.FindAsync(id, cancellationToken);
        if (!payers.ServiceProvider.GetRequiredService<Seals>().TryOpen(row, out var payment))
        {
            // Somebody planted or changed it. Nothing in it is worth comparing with, and nobody asks a bank about it.
            await payments.ReportAsync(row, ReportReason.BadSeal, cancellationToken);
            return null;
        }

        return new(payer, payment.ToOrder());
    }

    public async Task WakeAsync(ToldPayment payment, IReadOnlyList<ToldLine> lines, CancellationToken cancellationToken)
    {
        await using var payers = scopes.CreateScopeFor(payment.Payer);
        if (await payers.ServiceProvider.GetRequiredService<PaymentStore>().WakeAsync(payment.Order.Id, lines, cancellationToken))
        {
            signal.Wake();
        }
    }

    private async Task<(Guid Id, Guid Payer)?> FindRowAsync(Guid uetr, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({UetrSetting}, {uetr.ToString()}, true)", cancellationToken);
        var found = await database.Payments.Where(payment => payment.Uetr == uetr).Select(payment => new { payment.Id, payment.CustomerId }).SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : (found.Id, found.CustomerId);
    }
}
