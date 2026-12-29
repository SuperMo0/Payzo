using System.ComponentModel.DataAnnotations;
using BankGateway.CoreSystem;
using Microsoft.EntityFrameworkCore;
using TestBank.Core;

namespace TestBank.Controls;

/// <summary>
/// How the bank should behave with the payments of one account, so that people can see what Payzo does with a difficult bank. All of it
/// together: what isn't named is as usual again.
/// </summary>
/// <param name="WaitsSeconds">An order from this account waits so long in the bank before its turn comes, also if nobody waits for the answer any more.</param>
/// <param name="Refuses">What the bank says to an order from this account instead of carrying it out.</param>
/// <param name="GivesBack">The recipient's bank can't add money from this account, and sends it back.</param>
/// <param name="IsSilent">The bank does what it should, and answers nothing about it.</param>
/// <param name="SaysArrived">
/// False if the bank never says that money has arrived. Of its payers it then says only that the money has left (ACSC). To leave a
/// payment without an answer whether it arrived, tell both accounts, because Payzo asks both banks.
/// </param>
/// <param name="Messages">
/// What goes wrong with the messages that the bank sends by itself about this account. Those about the recipient's account come from the recipient's
/// bank, so for all messages of a payment tell both.
/// </param>
/// <param name="TellsName">False if the bank doesn't say whose account this is when somebody wants to pay into it.</param>
internal sealed record Wish(
    [property: Range(0, 3_600)] int WaitsSeconds = 0, Refusal? Refuses = null, GivesBack? GivesBack = null, bool IsSilent = false, bool SaysArrived = true,
    MessageTrouble? Messages = null, bool TellsName = true);

/// <summary>What <see cref="UnkindMessenger"/> does with a message.</summary>
internal enum MessageTrouble
{
    /// <summary>It comes a second time right after the first.</summary>
    Twice,

    /// <summary>What happened first is told last.</summary>
    MixedUp,

    /// <summary>It comes a minute and a half later.</summary>
    Late,

    /// <summary>It never comes, and the bank believes that it did.</summary>
    Never,
}

/// <summary>What the bank can say no with. The app explains each to the person.</summary>
internal enum Refusal
{
    NotEnoughMoney = BookingOutcome.NotEnoughMoney,
    OverLimit = BookingOutcome.OverLimit,
    UnknownAccount = BookingOutcome.UnknownAccount,
}

/// <param name="AfterSeconds">So long after it has left, the money is back. Until then nobody knows that it won't arrive.</param>
/// <param name="Reason">From ISO's list of return reasons. AC04 says that the account there is closed.</param>
internal sealed record GivesBack([property: Range(0, 3_600)] int AfterSeconds = 0, [property: RegularExpression("^[A-Z0-9]{4}$")] string Reason = "AC04");

/// <param name="Amount">In lira, such as 300.00.</param>
/// <param name="Reason">As in <see cref="GivesBack"/>. FOCR says that somebody asked for it.</param>
internal sealed record Return(
    [property: Range(typeof(decimal), "0.01", "1000000000")] decimal Amount, [property: RegularExpression("^[A-Z0-9]{4}$")] string Reason = "FOCR");

/// <param name="Phone">Such as +963944123456. It comes in the body, because an address stays in logs, and on staging it is somebody's real number.</param>
internal sealed record WhoseAccounts([property: Required, MaxLength(50)] string Phone)
{
    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="Told">How it should behave now. Null if nobody has said anything.</param>
internal sealed record ControlledAccount(string Bank, string Number, Wish? Told);

/// <summary>
/// Tells the test bank to be difficult. Each control names one account or one payment, and none is for a whole bank. So nobody who tries
/// something out changes the payments of somebody else. It works as the bank's own user in the books, never as the gateway's.
/// </summary>
internal sealed class TestControls(CoreDbContext books, TimeProvider time)
{
    /// <summary>The accounts that were opened with a phone number, at all banks here.</summary>
    public async Task<IReadOnlyList<ControlledAccount>> FindAsync(string phoneNumber, CancellationToken cancellationToken)
    {
        var accounts = await (
            from person in books.People
            where person.PhoneNumber == phoneNumber
            join account in books.Accounts on person.Id equals account.PersonId
            orderby account.OpenedAt
            select new { account.Bank, account.Number }).ToListAsync(cancellationToken);
        var numbers = accounts.Select(account => account.Number).ToList();
        var told = await books.Behaviours.AsNoTracking().Where(one => numbers.Contains(one.AccountNumber)).ToListAsync(cancellationToken);
        return [.. accounts.Select(account => new ControlledAccount(
            account.Bank, account.Number, told.SingleOrDefault(one => one.Bank == account.Bank && one.AccountNumber == account.Number) is { } behaviour ? ToWish(behaviour) : null))];
    }

    /// <returns>False if no customer has such an account.</returns>
    public async Task<bool> TellAsync(string bank, string account, Wish wish, CancellationToken cancellationToken)
    {
        if (!await books.Accounts.AnyAsync(one => one.Bank == bank && one.Number == account && one.PersonId != null, cancellationToken))
        {
            return false;
        }

        await books.Database.ExecuteSqlAsync(
            $"""
            insert into core.behaviours (bank, account_number, waits_seconds, refuses, gives_back_after_seconds, gives_back_reason, is_silent, says_arrived, messages, tells_name)
            values ({bank}, {account}, {wish.WaitsSeconds}, {wish.Refuses?.ToString()}, {wish.GivesBack?.AfterSeconds}, {wish.GivesBack?.Reason}, {wish.IsSilent}, {wish.SaysArrived}, {wish.Messages?.ToString()}, {wish.TellsName})
            on conflict (bank, account_number) do update set
              waits_seconds = excluded.waits_seconds, refuses = excluded.refuses, gives_back_after_seconds = excluded.gives_back_after_seconds,
              gives_back_reason = excluded.gives_back_reason, is_silent = excluded.is_silent, says_arrived = excluded.says_arrived,
              messages = excluded.messages, tells_name = excluded.tells_name
            """,
            cancellationToken);
        return true;
    }

    /// <summary>Sends money of a payment back from the recipient's bank now, for example because somebody has asked for it.</summary>
    /// <param name="partner">Whose payment it is, such as <c>payzo</c>.</param>
    /// <param name="reference">What the partner calls it.</param>
    public async Task<ReturnOutcome> SendBackAsync(string partner, string reference, Return back, CancellationToken cancellationToken)
    {
        await using var transaction = await books.Database.BeginTransactionAsync(cancellationToken);
        await books.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({$"returns/{partner}/{reference}"}, 0))", cancellationToken);
        if (await books.Bookings.AsNoTracking().SingleOrDefaultAsync(line => line.Partner == partner && line.Reference == reference && line.IsFromGateway, cancellationToken) is not { } payment)
        {
            return ReturnOutcome.UnknownPayment;
        }

        var sentBack = await books.Returns
            .Where(one => one.Bank == payment.Bank && one.Partner == partner && one.Reference == reference).SumAsync(one => one.Amount, cancellationToken);
        if (decimal.Round(back.Amount, 2) != back.Amount || sentBack + back.Amount > payment.Amount)
        {
            return ReturnOutcome.MoreThanThereIs;
        }

        books.Add(new ReturnedMoney
        {
            Id = Guid.CreateVersion7(),
            WithdrawalId = Guid.CreateVersion7(),
            Bank = payment.Bank,
            Partner = partner,
            Reference = reference,
            Amount = back.Amount,
            Reason = back.Reason,
            WasCredited = true,
            BookedAt = time.GetUtcNow(),
        });
        await books.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ReturnOutcome.SentBack;
    }

    private static Wish ToWish(Behaviour told) => new(
        told.WaitsSeconds, (Refusal?)told.Refuses, told.GivesBackAfterSeconds is { } after ? new(after, told.GivesBackReason!) : null, told.IsSilent, told.SaysArrived, told.Messages, told.TellsName);
}

internal enum ReturnOutcome
{
    SentBack,
    UnknownPayment,
    MoreThanThereIs,
}
