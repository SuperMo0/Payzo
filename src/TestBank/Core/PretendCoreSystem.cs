using BankGateway.CoreSystem;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TestBank.Core;

/// <summary>
/// The adapter between the gateway and the pretend system in a bank's cellar. It knows one bank, and works as the
/// gateway's user in the books, so it finds nothing but what customers have linked.
/// </summary>
internal sealed class PretendCoreSystem(string bank, CoreForGatewayDbContext books, TimeProvider time) : ICoreSystem
{
    public const string Lira = "SYP";

    /// <summary>The banks' days begin at midnight in Damascus, which is three hours ahead all year.</summary>
    private static readonly TimeSpan Damascus = TimeSpan.FromHours(3);

    public async Task<Person?> FindPersonAsync(string link, CancellationToken cancellationToken) =>
        await AccountBehindAsync(link, cancellationToken) is { } account
        && await books.People.AsNoTracking().SingleOrDefaultAsync(one => one.Id == account.PersonId, cancellationToken) is { } person
            ? new(person.Id.ToString(), person.Name, person.PhoneNumber, person.BornOn, account.Number)
            : null;

    public async Task<Balance?> ReadBalanceAsync(string link, CancellationToken cancellationToken) =>
        await AccountBehindAsync(link, cancellationToken) is { } account ? new(await BalanceOfAsync(account.Number, cancellationToken), Lira) : null;

    public async Task<NameAnswer> FindNameAsync(string partner, string accountNumber, CancellationToken cancellationToken) =>
        await books.Database.SqlQuery<string?>($"select core.name_of({bank}, {accountNumber}) as \"Value\"").SingleAsync(cancellationToken) is { } name
            ? new(NameOutcome.Told, name)
            : new(NameOutcome.NoSuchAccount);

    /// <remarks>
    /// The database checks the daily limits, in a trigger that the gateway's user can't change. So they hold also against a
    /// gateway that doesn't run this code any more.
    /// </remarks>
    public async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
    {
        if (order.Currency != Lira || order.Amount <= 0 || decimal.Round(order.Amount, 2) != order.Amount)
        {
            throw new ArgumentException("This bank books only whole hundredths of a lira.", nameof(order));
        }

        var from = await AccountBehindAsync(order.FromLink, cancellationToken);
        if (from is null)
        {
            // The link can have ended since, and the money has moved all the same.
            return await FindRepeatAsync() ?? new(BookingOutcome.UnknownAccount);
        }

        // Orders from the same account wait here for each other, so together they can't spend more than there is, and a
        // repeat finds the first one.
        await using var transaction = await books.Database.BeginTransactionAsync(cancellationToken);
        await books.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"{bank}/{from.Number}"}, 0))", cancellationToken);
        if (await FindRepeatAsync() is { } repeat)
        {
            return repeat;
        }

        // Only now, after the wait.
        var now = time.GetUtcNow();
        if (now >= order.NotAfter)
        {
            return new(BookingOutcome.TooLate);
        }

        if (await BalanceOfAsync(from.Number, cancellationToken) < order.Amount)
        {
            return new(BookingOutcome.NotEnoughMoney);
        }

        var line = new BookedLine
        {
            Id = Guid.CreateVersion7(),
            ArrivalId = Guid.CreateVersion7(),
            Bank = bank,
            ToBank = order.ToBank,
            Partner = order.Partner,
            Reference = order.Reference,
            FromAccount = from.Number,
            ToAccount = order.ToAccount,
            Amount = order.Amount,
            IsFromGateway = true,
            BookedAt = now,
        };
        books.Add(line);
        try
        {
            await books.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { ConstraintName: "daily_limit" })
        {
            return new(BookingOutcome.OverLimit);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation
        } reason)
        {
            // Somebody used this reference for another account, or there is no account to pay to.
            return new(reason.SqlState == PostgresErrorCodes.UniqueViolation ? BookingOutcome.ReferenceTaken : BookingOutcome.UnknownAccount);
        }

        await transaction.CommitAsync(cancellationToken);
        return new(BookingOutcome.Booked, await ToBookingAsync(line, cancellationToken));

        async Task<BookingAnswer?> FindRepeatAsync() =>
            await books.Bookings.AsNoTracking().SingleOrDefaultAsync(line => line.Bank == bank && line.Partner == order.Partner && line.Reference == order.Reference && line.IsFromGateway, cancellationToken) is not { } before ? null
            : (before.FromAccount, before.ToBank, before.ToAccount, before.Amount) == (from?.Number ?? before.FromAccount, order.ToBank, order.ToAccount, order.Amount)
                ? new(BookingOutcome.Booked, await ToBookingAsync(before, cancellationToken))
                : new(BookingOutcome.ReferenceTaken);
    }

    public async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
        await books.Bookings.AsNoTracking()
            .Where(line => (line.Bank == bank || line.ToBank == bank) && line.Partner == partner && line.Reference == reference && line.IsFromGateway)
            .OrderBy(line => line.Id).FirstOrDefaultAsync(cancellationToken) is { } line
            ? await ToBookingAsync(line, cancellationToken)
            : null;

    public async Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var begins = new DateTimeOffset(day, TimeOnly.MinValue, Damascus).ToUniversalTime();
        var (ends, now) = (begins.AddDays(1), time.GetUtcNow());
        var cameBack = books.Returns.Where(one => one.BookedAt >= begins && one.BookedAt < ends && one.BookedAt <= now);
        var lines = await books.Bookings.AsNoTracking()
            .Where(line => (line.Bank == bank || line.ToBank == bank) && line.IsFromGateway)
            .Where(line => (line.BookedAt >= begins && line.BookedAt < ends)
                || cameBack.Any(one => one.Bank == line.Bank && one.Partner == line.Partner && one.Reference == line.Reference))
            .OrderBy(line => line.BookedAt).ThenBy(line => line.Id)
            .ToListAsync(cancellationToken);
        // For all lines in one question, because the gateway reads whole days every few minutes.
        string[] references = [.. lines.Select(line => line.Reference)];
        var returns = (await books.Returns.AsNoTracking().Where(one => references.Contains(one.Reference)).ToListAsync(cancellationToken))
            .ToLookup(one => (one.Bank, one.Partner, one.Reference));
        return [.. lines.Select(line => ToBooking(line, returns[(line.Bank, line.Partner, line.Reference)]))];
    }

    public async Task EndLinkAsync(string link, CancellationToken cancellationToken)
    {
        if (Guid.TryParse(link, out var id))
        {
            await books.Links.Where(one => one.Bank == bank && one.Id == id).ExecuteDeleteAsync(cancellationToken);
        }
    }

    private async Task<BankAccount?> AccountBehindAsync(string link, CancellationToken cancellationToken) =>
        Guid.TryParse(link, out var id)
            ? await (
                from one in books.Links
                where one.Bank == bank && one.Id == id
                join account in books.Accounts on new { one.Bank, Number = one.AccountNumber } equals new { account.Bank, account.Number }
                select account).AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            : null;

    private async Task<decimal> BalanceOfAsync(string number, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var moved = await books.Bookings.Where(line => (line.ToBank == bank && line.ToAccount == number) || (line.Bank == bank && line.FromAccount == number))
            .SumAsync(line => line.ToBank == bank && line.ToAccount == number ? line.Amount : -line.Amount, cancellationToken);
        var cameBack = await books.Returns.Where(one => one.BookedAt <= now)
            .Where(one => books.Bookings.Any(line => line.Bank == bank && line.FromAccount == number && line.Bank == one.Bank && line.Partner == one.Partner && line.Reference == one.Reference))
            .SumAsync(one => one.Amount, cancellationToken);
        // What the recipient's bank couldn't add was never there, not even before it is back at the payer's.
        var wentAgain = await books.Returns.Where(one => one.BookedAt <= now || !one.WasCredited)
            .Where(one => books.Bookings.Any(line => line.ToBank == bank && line.ToAccount == number && line.Bank == one.Bank && line.Partner == one.Partner && line.Reference == one.Reference))
            .SumAsync(one => one.Amount, cancellationToken);
        return moved + cameBack - wentAgain;
    }

    private async Task<Booking> ToBookingAsync(BookedLine line, CancellationToken cancellationToken) => ToBooking(
        line,
        await books.Returns.AsNoTracking().Where(one => one.Bank == line.Bank && one.Partner == line.Partner && one.Reference == line.Reference).ToListAsync(cancellationToken));

    /// <summary>The pretend banks book both sides at once. So what has left has also arrived, unless the other bank couldn't add it.</summary>
    /// <param name="cameBack">All that came back of it, or will.</param>
    private Booking ToBooking(BookedLine line, IEnumerable<ReturnedMoney> cameBack)
    {
        var now = time.GetUtcNow();
        var returns = cameBack.OrderBy(one => one.BookedAt).ThenBy(one => one.Id).ToList();
        var (isHere, isThere, hasArrived) = (line.Bank == bank, line.ToBank == bank, returns.All(one => one.WasCredited));
        return new(
            line.Partner, line.Reference, line.Bank, line.FromAccount, line.ToBank, line.ToAccount, line.Amount, Lira,
            LineReference: isHere ? line.Id.ToString("N") : null,
            ArrivalReference: isThere && hasArrived ? line.ArrivalId.ToString("N") : null,
            line.BookedAt,
            hasArrived,
            returns.Where(one => one.BookedAt <= now)
                .Select(one => new BookedReturn(
                    isHere ? one.Id.ToString("N") : null, isThere && one.WasCredited ? one.WithdrawalId.ToString("N") : null, one.Amount, one.Reason, one.BookedAt))
                .ToArray());
    }
}
