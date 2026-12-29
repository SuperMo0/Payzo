using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Recipients;

/// <param name="Name">The full name, as it was with the last payment.</param>
/// <param name="LastPayment">The id of that payment. It stands for the person in <see cref="Intents.MakeIntentRequest.SamePersonAs"/>.</param>
/// <param name="LastPaidAt">When that was.</param>
internal sealed record PersonPaid(string Name, Guid LastPayment, DateTimeOffset LastPaidAt)
{
    /// <summary>Never the name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{LastPayment}";
}

/// <param name="People">Whoever was paid last comes first.</param>
internal sealed record PeoplePaidResponse(IReadOnlyList<PersonPaid> People);

/// <summary>The people whom somebody has paid before, so that they never type a number twice.</summary>
internal static class PeoplePaid
{
    private const int Most = 20;

    public static void MapPeoplePaid(this IEndpointRouteBuilder api) =>
        api.MapGet("/recipients", async (PaymentsDbContext database, CurrentCustomer customer, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                // The last payment to each, if the money really went there. An account that they have typed is an entry of its own, also if it belongs to one of
                // the others: they must not learn that.
                var last = database.Database.SqlQuery<Guid>(
                    $"""
                    select distinct on (coalesce(recipient_id::text, to_account_lookup)) id as "Value"
                    from payments.payments
                    where customer_id = {customer.Id} and state in ('completed', 'settled')
                    order by coalesce(recipient_id::text, to_account_lookup), id desc
                    """);
                var found = await database.Records.AsNoTracking()
                    .Where(record => !record.IsIncoming && last.Contains(record.PaymentId))
                    .OrderByDescending(record => record.Id)
                    .Take(Most)
                    .ToListAsync(cancellationToken);
                return TypedResults.Ok(new PeoplePaidResponse([.. records.Open(found).Select(open => new PersonPaid(open.Person, open.Row.PaymentId, open.Row.ApprovedAt))]));
            })
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getPeoplePaid")
            .WithTags("Payments")
            .WithSummary("The people whom the person has paid before, the last one first.");
}
