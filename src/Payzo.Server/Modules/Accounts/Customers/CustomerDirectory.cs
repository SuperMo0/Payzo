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

    /// <summary>
    /// How many wrong ones a phone can have since it signed in, with right ones in between. Nobody mistypes that often in the 90
    /// days that a session lasts at most, and it is all that somebody with a copy of the cookie can ever guess.
    /// </summary>
    private const int MostOnOnePhone = 2_000;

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
    /// Says how long the current customer has to wait before a PIN is looked at, if there were too many wrong ones. Ask this
    /// before anything that a flood of tries could use up. <see cref="CheckPinAsync"/> asks again.
    /// </summary>
    /// <param name="session">As in <see cref="CheckPinAsync"/>.</param>
    public async Task<TimeSpan?> FindWaitAsync(Guid id, Guid? session, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await database.Customers.AsNoTracking().SingleAsync(one => one.Id == id, cancellationToken);
        return WaitAt(customer, await FindPlaceAsync(customer, session, cancellationToken));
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
    /// The phone where it was typed, or null while signing in, which counts like one more phone. Five wrong ones from a phone
    /// count for the whole account, and what is typed there afterwards only for that phone. Somebody with a stolen phone, its
    /// SIM card or a copied cookie can so make the owner wait once with each, and not for ever.
    /// </param>
    /// <param name="cancellationToken">Stops waiting for a turn. From the check on, nothing looks at it.</param>
    public async Task<PinCheck> CheckPinAsync(Guid id, string pin, Guid? session, CancellationToken cancellationToken)
    {
        // Tries at the same moment wait here for each other, so there are never more than five, and each is counted
        // before anybody hears whether it was right.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await GetLockedAsync(id, cancellationToken);
        var place = await FindPlaceAsync(customer, session, cancellationToken);

        // From here on, nothing looks at the cancellation token: whoever hangs up can't take a try back.
        if (WaitAt(customer, place) is { } wait)
        {
            return new(IsRight: false, wait);
        }

        var now = time.GetUtcNow();
        var isRight = await customers.CheckPasswordAsync(customer, pin);
        var hasPausedEverybody = false;
        if (isRight)
        {
            Ensure(await customers.ResetAccessFailedCountAsync(customer));
        }
        else if (place.UsedUpAt is null)
        {
            Ensure(await customers.AccessFailedAsync(customer));
            if (customer.AccessFailedCount >= FreeTries)
            {
                customer.PaymentsLockedAt ??= now;
                Ensure(await customers.SetLockoutEndDateAsync(customer, now + PauseAfter(customer.AccessFailedCount)));
                hasPausedEverybody = true;
            }
        }

        // On a phone that has used up its five, the right PIN gives none back: it can be the owner's, and the wrong ones those of
        // somebody with a copy of its cookie. It has to sign in again. Whoever signs in has just shown that they hold the number.
        var after = !isRight ? place.AfterWrongPin(now) : session is not null && place.UsedUpAt is not null ? place : place with { WrongPins = 0, PausedUntil = null };
        await SaveAsync(id, session, after);
        if (hasPausedEverybody)
        {
            // If this place has used up its own just now, or if the five were counted before, no other phone has to pay for it.
            await UseUpWhereTheyWereTypedAsync(id, now, alsoPhone: false);
        }

        await transaction.CommitAsync(CancellationToken.None);
        return new(isRight, Wait: null, HasLockedPayments: customer.PaymentsLockedAt == now)
        {
            TriesLeft = after.UsedUpAt is null ? Math.Max(0, FreeTries - Math.Max(customer.AccessFailedCount, after.WrongPins)) : 0,
        };
    }

    /// <summary>
    /// The five can come from several places: four from a copied cookie, and the fifth from signing in, from another stolen phone or
    /// from the owner, who has mistyped once. Without this, that would work again after each new PIN. So each lock costs one of
    /// them: signing in, if it helped, which takes nothing away from the owner, and the phone on which the most were typed. A
    /// phone with fewer wrong ones than signing in pays nothing.
    /// </summary>
    private async Task UseUpWhereTheyWereTypedAsync(Guid id, DateTimeOffset now, bool alsoPhone)
    {
        await database.Customers.Where(one => one.Id == id && one.SignInWrongPins > 0 && one.SignInPinsUsedUpAt == null)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.SignInPinsUsedUpAt, now), CancellationToken.None);
        if (alsoPhone)
        {
            var most = database.Sessions
                .Where(one => one.CustomerId == id && one.PinsUsedUpAt == null && one.WrongPins > database.Customers.Single(customer => customer.Id == id).SignInWrongPins)
                .OrderByDescending(one => one.WrongPins).ThenBy(one => one.Id)
                .Select(one => one.Id)
                .Take(1);
            await database.Sessions.Where(one => most.Contains(one.Id)).ExecuteUpdateAsync(one => one.SetProperty(it => it.PinsUsedUpAt, now), CancellationToken.None);
        }
    }

    private TimeSpan? WaitAt(Customer customer, PinPlace place)
    {
        var until = place.PausedUntil > (customer.LockoutEnd ?? default) ? place.PausedUntil : customer.LockoutEnd;
        return until - time.GetUtcNow() is { Ticks: > 0 } wait ? wait : null;
    }

    private async Task<PinPlace> FindPlaceAsync(Customer customer, Guid? session, CancellationToken cancellationToken) =>
        session is null
            ? new(customer.SignInWrongPins, InAll: 0, customer.SignInPinPausedUntil, customer.SignInPinsUsedUpAt)
            : await database.Sessions.Where(one => one.Id == session)
                .Select(one => new PinPlace(one.WrongPins, one.WrongPinsInAll, one.PinPausedUntil, one.PinsUsedUpAt)).SingleAsync(cancellationToken);

    private Task<int> SaveAsync(Guid id, Guid? session, PinPlace place) => session is null
        ? database.Customers.Where(one => one.Id == id).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.SignInWrongPins, place.WrongPins).SetProperty(it => it.SignInPinPausedUntil, place.PausedUntil)
                .SetProperty(it => it.SignInPinsUsedUpAt, place.UsedUpAt),
            CancellationToken.None)
        : database.Sessions.Where(one => one.Id == session).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.WrongPins, place.WrongPins).SetProperty(it => it.WrongPinsInAll, place.InAll).SetProperty(it => it.PinPausedUntil, place.PausedUntil)
                .SetProperty(it => it.PinsUsedUpAt, place.UsedUpAt),
            CancellationToken.None);

    private static TimeSpan PauseAfter(int wrongPins)
    {
        var pause = FirstPause * Math.Pow(2, Math.Min(wrongPins - FreeTries, 10));
        return pause < LongestPause ? pause : LongestPause;
    }

    /// <summary>What is known about one place where PINs are typed: a phone, or signing in.</summary>
    /// <param name="WrongPins">How many in a row.</param>
    /// <param name="InAll">How many since the phone signed in. Signing in doesn't count them: the right PIN comes with a code there.</param>
    /// <param name="PausedUntil">Until then, no PIN counts there.</param>
    /// <param name="UsedUpAt">Since when wrong ones from there count only there.</param>
    private sealed record PinPlace(int WrongPins, int InAll, DateTimeOffset? PausedUntil, DateTimeOffset? UsedUpAt)
    {
        public PinPlace AfterWrongPin(DateTimeOffset now) => new(
            WrongPins + 1, InAll + 1,
            WrongPins + 1 < FreeTries ? PausedUntil : now + PauseAfter(WrongPins + 1),
            UsedUpAt ?? (WrongPins + 1 >= FreeTries || InAll + 1 >= MostOnOnePhone ? now : null));
    }

    /// <summary>Whether five wrong PINs have locked the current customer's payments.</summary>
    public async Task<bool> ArePaymentsLockedAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Customers.AnyAsync(customer => customer.Id == id && customer.PaymentsLockedAt != null, cancellationToken);
    }

    /// <summary>
    /// Gives the current customer another PIN. That also ends the wait after too many wrong ones, and opens payments again.
    /// It gives nothing back to a phone where five wrong ones were typed, or to signing in (<see cref="CheckPinAsync"/>).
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
        await database.Sessions.Where(one => one.Id == session).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.WrongPins, it => it.PinsUsedUpAt == null ? 0 : it.WrongPins).SetProperty(it => it.PinPausedUntil, (DateTimeOffset?)null),
            cancellationToken);
        await database.Customers.Where(one => one.Id == id)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.SignInPinPausedUntil, (DateTimeOffset?)null).SetProperty(it => it.SignInPinsUsedUpAt, (DateTimeOffset?)null), cancellationToken);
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
internal readonly record struct PinCheck(bool IsRight, TimeSpan? Wait, bool HasLockedPayments = false)
{
    /// <summary>How many more wrong ones there can be before the PIN has to wait.</summary>
    public int TriesLeft { get; init; }
}
