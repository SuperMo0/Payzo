using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>Finds customers, and checks their PIN.</summary>
internal sealed class CustomerDirectory(
    AccountsDbContext database, UserManager<Customer> customers, Phones phones, PersonalDataEncryption encryption, TimeProvider time)
{
    /// <summary>
    /// Holds the lookup of one phone number until the end of the transaction. The database then also shows
    /// the row with exactly that number, for reading only.
    /// </summary>
    public const string PhoneLookupSetting = "payzo.phone_lookup";

    private const int FreeTries = 5;
    private static readonly TimeSpan FirstPause = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LongestPause = TimeSpan.FromDays(1);

    /// <summary>
    /// The only way to a customer before anybody is signed in. Call it only for somebody who proved with a
    /// code that the number is theirs: the answer says whether it has an account.
    /// </summary>
    public async Task<Guid?> FindIdAsync(PhoneNumber phone, CancellationToken cancellationToken) => (await FindAsync(phone, cancellationToken))?.Id;

    /// <summary>
    /// Who has this number, for signing in and for whoever wants to pay them (<see cref="PhoneBook"/>). The name is null until
    /// a bank has given it.
    /// </summary>
    public async Task<(Guid Id, string? Name)?> FindAsync(PhoneNumber phone, CancellationToken cancellationToken)
    {
        var lookup = phones.Lookup(phone);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({PhoneLookupSetting}, {lookup}, true)", cancellationToken);
        var found = await database.Customers
            .Where(customer => customer.UserName == lookup)
            .Select(customer => new { customer.Id, customer.Phone, customer.Name })
            .SingleOrDefaultAsync(cancellationToken);

        // Whoever can write to the database could move the lookup of their own number into somebody else's row, and then
        // only the PIN would be left to guess. The encrypted number can't be moved.
        return found is null ? null
            : encryption.Decrypt(found.Phone, Customer.PhonePlace(found.Id)) != phone.International ? throw new InvalidOperationException($"The lookup of customer {found.Id} belongs to another number.")
            : (found.Id, found.Name is { } name ? encryption.Decrypt(name, Customer.NamePlace(found.Id)) : null);
    }

    /// <summary>
    /// Checks the PIN of the current customer. After five wrong ones in a row, the next try must wait for 15 minutes,
    /// and after each further one twice as long, up to a day. Identity's own pause is always the same. Only somebody who
    /// holds the phone gets this far, so a stranger can't make its owner wait. The fifth also locks payments until there is
    /// a new PIN.
    /// </summary>
    /// <param name="id">The current customer.</param>
    /// <param name="pin">What they typed.</param>
    /// <param name="session">
    /// The phone where it was typed, or null while signing in. Five wrong ones from a phone count for the whole account, and
    /// what is typed there afterwards only for that phone. Somebody with a stolen phone or a copied cookie can so make the
    /// owner wait once, and not for ever.
    /// </param>
    /// <param name="cancellationToken">Stops waiting for a turn. From the check on, nothing looks at it.</param>
    public async Task<PinCheck> CheckPinAsync(Guid id, string pin, Guid? session, CancellationToken cancellationToken)
    {
        // Tries at the same moment wait here for each other, so there are never more than five, and each is counted
        // before anybody hears whether it was right.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await GetLockedAsync(id, cancellationToken);
        var phone = session is null ? null : await database.Sessions.AsNoTracking().SingleAsync(one => one.Id == session, cancellationToken);

        // From here on, nothing looks at the cancellation token: whoever hangs up can't take a try back.
        var now = time.GetUtcNow();
        var pausedUntil = phone?.PinPausedUntil > (customer.LockoutEnd ?? default) ? phone.PinPausedUntil : customer.LockoutEnd;
        if (pausedUntil - now is { Ticks: > 0 } wait)
        {
            return new(IsRight: false, wait);
        }

        var isRight = await customers.CheckPasswordAsync(customer, pin);
        if (isRight)
        {
            Ensure(await customers.ResetAccessFailedCountAsync(customer));
        }
        else if (phone?.PinsUsedUpAt is null)
        {
            Ensure(await customers.AccessFailedAsync(customer));
            if (customer.AccessFailedCount >= FreeTries)
            {
                customer.PaymentsLockedAt ??= now;
                Ensure(await customers.SetLockoutEndDateAsync(customer, now + PauseAfter(customer.AccessFailedCount)));
            }
        }

        if (phone is not null && (!isRight || phone.WrongPins > 0))
        {
            var wrong = isRight ? 0 : phone.WrongPins + 1;
            DateTimeOffset? paused = wrong >= FreeTries ? now + PauseAfter(wrong) : null;
            var usedUp = phone.PinsUsedUpAt ?? (wrong >= FreeTries ? now : null);
            await database.Sessions.Where(one => one.Id == phone.Id).ExecuteUpdateAsync(
                one => one.SetProperty(it => it.WrongPins, wrong).SetProperty(it => it.PinPausedUntil, paused).SetProperty(it => it.PinsUsedUpAt, usedUp),
                CancellationToken.None);
        }

        await transaction.CommitAsync(CancellationToken.None);
        return new(isRight, Wait: null, HasLockedPayments: customer.PaymentsLockedAt == now);
    }

    private static TimeSpan PauseAfter(int wrongPins)
    {
        var pause = FirstPause * Math.Pow(2, Math.Min(wrongPins - FreeTries, 10));
        return pause < LongestPause ? pause : LongestPause;
    }

    /// <summary>Whether five wrong PINs have locked the current customer's payments.</summary>
    public async Task<bool> ArePaymentsLockedAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Customers.AnyAsync(customer => customer.Id == id && customer.PaymentsLockedAt != null, cancellationToken);
    }

    /// <summary>
    /// Gives the current customer another PIN. That also ends the wait after too many wrong ones, and opens payments again.
    /// Only a phone where five wrong ones were typed still can't pay with the PIN (<see cref="CheckPinAsync"/>).
    /// </summary>
    /// <param name="session">The phone that they use for it. It doesn't have to wait any more either.</param>
    /// <returns>False if another phone changed it at this very moment, so that the approval came from the PIN before.</returns>
    public async Task<bool> ChangePinAsync(Approval approval, Guid id, string pin, Guid session, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.ChangePin);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await GetLockedAsync(id, cancellationToken);
        if (customer.SecurityStamp != approval.SecurityStamp)
        {
            return false;
        }

        // Identity changes a password only for somebody who knows the old one, or with a token. The approval stands for both.
        Ensure(await customers.ResetPasswordAsync(customer, await customers.GeneratePasswordResetTokenAsync(customer), pin));
        Ensure(await customers.ResetAccessFailedCountAsync(customer));
        customer.PaymentsLockedAt = null;
        Ensure(await customers.SetLockoutEndDateAsync(customer, lockoutEnd: null));
        await database.Sessions.Where(one => one.Id == session)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.WrongPins, 0).SetProperty(it => it.PinPausedUntil, (DateTimeOffset?)null), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Identity makes a new one with every new PIN. So what was kept with an older one is over.</summary>
    public async Task<string> GetSecurityStampAsync(Guid id)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        return (await database.Customers.Where(customer => customer.Id == id).Select(customer => customer.SecurityStamp).SingleAsync())!;
    }

    /// <summary>Whether the current customer may choose this PIN, or whether it is too easy to guess.</summary>
    public async Task<bool> MayChooseAsync(Guid id, string pin, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await database.Customers.AsNoTracking().SingleAsync(customer => customer.Id == id, cancellationToken);
        foreach (var rule in customers.PasswordValidators)
        {
            if (!(await rule.ValidateAsync(customers, customer, pin)).Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The current customer's number.</summary>
    public async Task<PhoneNumber> GetPhoneAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var phone = await database.Customers.Where(customer => customer.Id == id).Select(customer => customer.Phone).SingleAsync(cancellationToken);
        return new(encryption.Decrypt(phone, Customer.PhonePlace(id)));
    }

    /// <summary>
    /// The current customer, whom no other request can change until the end of the transaction. It has to be the first time
    /// that this request loads them, because EF Core doesn't look at the database for somebody it knows already.
    /// </summary>
    public Task<Customer> GetLockedAsync(Guid id, CancellationToken cancellationToken) =>
        database.Customers.FromSql($"select * from accounts.customers where id = {id} for update").SingleAsync(cancellationToken);

    /// <summary>Identity answers what went wrong instead of throwing.</summary>
    public static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Identity refused to change a customer: {result}");
        }
    }
}

/// <param name="IsRight">Whether it was the right PIN.</param>
/// <param name="Wait">How long to wait, if there were too many wrong ones. Then this one wasn't even looked at.</param>
/// <param name="HasLockedPayments">Whether it was the one that locked payments.</param>
internal readonly record struct PinCheck(bool IsRight, TimeSpan? Wait, bool HasLockedPayments = false);
