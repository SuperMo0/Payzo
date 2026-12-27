using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.QrCodes;

/// <summary>Keeps which code is whose.</summary>
internal sealed partial class QrCodeStore(PaymentsDbContext database, CurrentCustomer customer, KeyedHash hash, TimeProvider time, ILogger<QrCodeStore> logger)
{
    /// <summary>
    /// Shows this transaction the one code with exactly this id, whoever it belongs to, for reading only (the policy <c>shown_code</c>). An
    /// id can't be guessed, so only somebody who has seen the code gets that far.
    /// </summary>
    public const string ShownCodeSetting = "payzo.shown_code";

    /// <summary>The code of the current customer. The first time, it is made.</summary>
    public async Task<Guid> GetMineAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var mine = await FindMineAsync(cancellationToken);
        if (mine is not null && !IsOurs(mine))
        {
            NotOurs(customer.Id);
            await database.QrCodes.Where(code => code.CustomerId == customer.Id).ExecuteDeleteAsync(cancellationToken);
            mine = null;
        }

        if (mine is null)
        {
            var id = new Guid(RandomNumberGenerator.GetBytes(16), bigEndian: true);
            // Two phones can ask for the first time at the same moment. The second one waits here for the first, and then finds its code.
            await database.Database.ExecuteSqlAsync(
                $"""
                insert into payments.qr_codes (id, customer_id, made_at, seal)
                values ({id}, {customer.Id}, {time.GetUtcNow()}, {SealOf(id, customer.Id)})
                on conflict (customer_id) do nothing
                """,
                cancellationToken);
            mine = await FindMineAsync(cancellationToken) ?? throw new InvalidOperationException("The code was taken away again at the same moment.");
            await transaction.CommitAsync(cancellationToken);
        }

        return mine.Id;
    }

    /// <summary>Whose code this is.</summary>
    /// <returns>Null if there is none, also if there was one before that they have replaced.</returns>
    public async Task<Guid?> FindCustomerAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({ShownCodeSetting}, {id.ToString()}, true)", cancellationToken);
        var code = await database.QrCodes.AsNoTracking().SingleOrDefaultAsync(code => code.Id == id, cancellationToken);
        if (code is not null && !IsOurs(code))
        {
            NotOurs(code.CustomerId);
            return null;
        }

        return code?.CustomerId;
    }

    private Task<QrCode?> FindMineAsync(CancellationToken cancellationToken) =>
        database.QrCodes.AsNoTracking().SingleOrDefaultAsync(code => code.CustomerId == customer.Id, cancellationToken);

    private bool IsOurs(QrCode code) => code.Seal.Length > 0 ||
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code.Seal), Encoding.ASCII.GetBytes(SealOf(code.Id, code.CustomerId)));

    private string SealOf(Guid id, Guid customer) => hash.Of("qr-code", $"{id}/{customer}");

    [LoggerMessage(LogLevel.Error, "The QR code of customer {CustomerId} has no good seal, so it leads to nobody. Somebody made or changed it in the database.")]
    private partial void NotOurs(Guid customerId);
}
