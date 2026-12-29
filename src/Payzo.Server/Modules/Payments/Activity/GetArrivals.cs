using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Payzo.Server.Modules.Payments.Activity;

/// <summary>Money that came to this person, is on its way to them, or went back. Open apps ask for it all the time, so it has only what they say about it.</summary>
/// <param name="Direction">Whether somebody sent it to this person. Otherwise it is their own, and came back.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">In hundredths of a lira.</param>
/// <param name="ChangedAt">When its state last changed.</param>
internal sealed record ArrivalResponse(Guid Id, PaymentState State, PaymentDirection Direction, string Person, long Amount, string Currency, DateTimeOffset ChangedAt)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id} {State}";
}

/// <summary>
/// Money of a completed payment that went back: it came back to this person, or left their account again. The payment stays "completed", and to an app that
/// means "you got it". So this is a list of its own, and such a payment isn't among the arrivals any more.
/// </summary>
/// <param name="Id">Of this part. A payment can go back in several, and each is news once.</param>
/// <param name="Payment">The payment that it belongs to.</param>
/// <param name="Direction">In if this person had got the money, and out if it was their own.</param>
/// <param name="Person">The full name of the other person.</param>
/// <param name="Amount">What went back this time, in hundredths of a lira.</param>
/// <param name="PaymentAmount">What the whole payment was about.</param>
/// <param name="ChangedAt">When Payzo heard of it. The payment has changed at that moment too.</param>
internal sealed record MoneyBackResponse(
    Guid Id, Guid Payment, PaymentDirection Direction, string Person, long Amount, long PaymentAmount, string Currency, DateTimeOffset ChangedAt)
{
    /// <summary>Never a name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{Id}";
}

/// <param name="Arrivals">What changed last comes first.</param>
/// <param name="Back">What went back after its payment was completed, the last part first.</param>
internal sealed record ArrivalsResponse(IReadOnlyList<ArrivalResponse> Arrivals, IReadOnlyList<MoneyBackResponse> Back);

/// <summary>How an open app hears that money has arrived (ADR 0011).</summary>
internal static class GetArrivals
{
    private const int LastFew = 5;

    /// <summary>
    /// The index for this has the first condition (<see cref="PaymentRecord.Configuration"/>), so it stays quick for somebody with many payments. It doesn't have
    /// the second, because hardly any payment has money back. No filter for the customer: the database shows only their own records.
    /// </summary>
    public static IQueryable<PaymentRecord> LastArrivals(this PaymentsDbContext database, int most) =>
        database.Records.AsNoTracking()
            .Where(record => record.State == PaymentState.Returned
                || (record.IsIncoming && (record.State == PaymentState.Settled || record.State == PaymentState.Completed)))
            .Where(record => record.State == PaymentState.Returned || record.AmountBack == null)
            .OrderByDescending(record => record.ChangedAt)
            .Take(most);

    public static void MapGetArrivals(this IEndpointRouteBuilder api) =>
        api.MapGet("/arrivals", async ([Range(1, 20)] int? limit, PaymentsDbContext database, Records records, CancellationToken cancellationToken) =>
            {
                await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
                var found = await database.LastArrivals(limit ?? LastFew).ToListAsync(cancellationToken);
                var parts = await database.MoneyBack.AsNoTracking().OrderByDescending(part => part.Id).Take(limit ?? LastFew)
                    .Join(database.Records, part => part.PaymentId, record => record.PaymentId, (part, record) => new { Part = part, Record = record })
                    .OrderByDescending(one => one.Part.Id)
                    .ToListAsync(cancellationToken);
                return TypedResults.Ok(new ArrivalsResponse(
                    [
                        .. records.Open(found).Select(open => new ArrivalResponse(
                            open.Row.PaymentId, open.Row.State, DirectionOf(open), open.Person, open.Row.Amount, open.Row.Currency, open.Row.ChangedAt)),
                    ],
                    [
                        .. from one in parts
                           from open in records.Open([one.Record])
                           select new MoneyBackResponse(
                               one.Part.Id, one.Part.PaymentId, DirectionOf(open), open.Person, one.Part.Amount, open.Row.Amount, one.Part.Currency, one.Part.BookedAt),
                    ]));
            })
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .WithName("getArrivals")
            .WithTags("Payments")
            .WithSummary("The last few payments that came to the person, are on their way to them or went back, what changed last first. And beside them, what went back after its payment was completed. An open app asks this every few seconds.");

    private static PaymentDirection DirectionOf(OpenRecord open) => open.Row.IsIncoming ? PaymentDirection.In : PaymentDirection.Out;
}
