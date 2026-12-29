using BankGateway.CoreSystem;
using Microsoft.EntityFrameworkCore;
using TestBank.Core;

namespace TestBank.Controls;

/// <summary>
/// The same core system, which looks first whether somebody has told it how to behave with an account (<see cref="TestControls"/>). It takes
/// the place of the usual one only where the controls are switched on.
/// </summary>
internal sealed partial class UnkindCoreSystem(
    string bank, PretendCoreSystem right, CoreDbContext books, IServiceScopeFactory scopes, TimeProvider time, ILogger<UnkindCoreSystem> logger) : ICoreSystem
{
    public Task<Person?> FindPersonAsync(string link, CancellationToken cancellationToken) => right.FindPersonAsync(link, cancellationToken);

    public Task<Balance?> ReadBalanceAsync(string link, CancellationToken cancellationToken) => right.ReadBalanceAsync(link, cancellationToken);

    public async Task<NameAnswer> FindNameAsync(string partner, string accountNumber, CancellationToken cancellationToken)
    {
        var answer = await right.FindNameAsync(partner, accountNumber, cancellationToken);
        if (await FindAsync(accountNumber, cancellationToken) is not { } told)
        {
            return answer;
        }

        await HangIfSilentAsync(told, cancellationToken);
        return told.TellsName ? answer : new(NameOutcome.NotTold);
    }

    public Task EndLinkAsync(string link, CancellationToken cancellationToken) => right.EndLinkAsync(link, cancellationToken);

    public async Task<BookingAnswer> BookAsync(BookingOrder order, CancellationToken cancellationToken)
    {
        if (await right.FindPersonAsync(order.FromLink, cancellationToken) is not { } payer || await FindAsync(payer.AccountNumber, cancellationToken) is not { } told)
        {
            return await right.BookAsync(order, cancellationToken);
        }

        // As in a real system with a queue: whoever waits for the answer can give up, and the order is carried out all the same.
        var work = Task.Run(() => CarryOutAsync(order, told), CancellationToken.None);
        var answer = await work.WaitAsync(cancellationToken);
        await HangIfSilentAsync(told, cancellationToken);
        return answer.Booking is { } booking ? answer with { Booking = await AsToldAsync(booking, cancellationToken) } : answer;
    }

    public async Task<Booking?> FindBookingAsync(string partner, string reference, CancellationToken cancellationToken) =>
        await right.FindBookingAsync(partner, reference, cancellationToken) is { } booking ? await AsToldAsync(booking, cancellationToken) : null;

    /// <summary>
    /// It says the same as the answers about single payments. But it never falls silent: the list is for a whole bank, and one account that
    /// somebody tries something out with holds up nobody else.
    /// </summary>
    public async Task<IReadOnlyList<Booking>> ListDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var sayNothing = await books.Behaviours.Where(one => one.Bank == bank && !one.SaysArrived).Select(one => one.AccountNumber).ToHashSetAsync(cancellationToken);
        return
        [
            .. from booking in await right.ListDayAsync(day, cancellationToken)
               select AccountsHere(booking).Any(sayNothing.Contains) ? WithoutArrival(booking) : booking,
        ];
    }

    /// <summary>With its own connection to the books, because the request that brought the order may be over by then.</summary>
    private async Task<BookingAnswer> CarryOutAsync(BookingOrder order, Behaviour told)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(told.WaitsSeconds), time);
            await using var scope = scopes.CreateAsyncScope();
            var core = ActivatorUtilities.CreateInstance<PretendCoreSystem>(scope.ServiceProvider, bank);
            if (await core.FindBookingAsync(order.Partner, order.Reference, CancellationToken.None) is null)
            {
                if (told.Refuses is { } refusal)
                {
                    return new(refusal);
                }

                if (told.GivesBackAfterSeconds is { } after)
                {
                    await PlanReturnAsync(scope.ServiceProvider.GetRequiredService<CoreDbContext>(), order, told.GivesBackReason!, TimeSpan.FromSeconds(after));
                }
            }

            return await core.BookAsync(order, CancellationToken.None);
        }
        catch (Exception error)
        {
            CannotCarryOut(bank, error); // nobody may be waiting any more who would say so
            throw;
        }
    }

    /// <summary>
    /// Written down before the money leaves, so that at no moment anybody sees it in the recipient's account. If nothing is booked in the end,
    /// for example because there isn't enough money, it says nothing.
    /// </summary>
    private Task<int> PlanReturnAsync(CoreDbContext asBank, BookingOrder order, string reason, TimeSpan after) => asBank.Database.ExecuteSqlAsync(
        $"""
        insert into core.returns (id, withdrawal_id, bank, partner, reference, amount, reason, was_credited, booked_at)
        values ({Guid.CreateVersion7()}, {Guid.CreateVersion7()}, {bank}, {order.Partner}, {order.Reference}, {order.Amount}, {reason}, false, {time.GetUtcNow() + after})
        on conflict do nothing
        """);

    /// <summary>What this bank says about a payment that touches one or two of its accounts.</summary>
    private async Task<Booking> AsToldAsync(Booking booking, CancellationToken cancellationToken)
    {
        var saysArrived = true;
        foreach (var account in AccountsHere(booking))
        {
            if (await FindAsync(account, cancellationToken) is { } told)
            {
                await HangIfSilentAsync(told, cancellationToken);
                saysArrived &= told.SaysArrived;
            }
        }

        return saysArrived ? booking : WithoutArrival(booking);
    }

    /// <summary>One or both of the two. What was told to an account at another bank is none of this one's business.</summary>
    private IEnumerable<string> AccountsHere(Booking booking) =>
        from side in ((string Bank, string Account)[])[(booking.FromBank, booking.FromAccount), (booking.ToBank, booking.ToAccount)]
        where side.Bank == bank
        select side.Account;

    private static Booking WithoutArrival(Booking booking) =>
        booking with { HasArrived = false, ArrivalReference = null, Returns = [.. booking.Returns.Select(back => back with { WithdrawalReference = null })] };

    private Task HangIfSilentAsync(Behaviour told, CancellationToken cancellationToken) =>
        told.IsSilent ? Task.Delay(Timeout.InfiniteTimeSpan, time, cancellationToken) : Task.CompletedTask;

    private Task<Behaviour?> FindAsync(string account, CancellationToken cancellationToken) =>
        books.Behaviours.AsNoTracking().SingleOrDefaultAsync(one => one.Bank == bank && one.AccountNumber == account, cancellationToken);

    [LoggerMessage(LogLevel.Error, "An order that waited at {Bank} couldn't be carried out.")]
    private partial void CannotCarryOut(string bank, Exception error);
}
