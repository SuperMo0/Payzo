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
    /// How many wrong ones a phone can have in two weeks, with right ones in between. At ten PINs a day, only somebody who gets
    /// every seventh wrong comes that far. And somebody with a copy of the cookie has 133 guesses until the session ends.
    /// </summary>
    private const int MostInTwoWeeks = 20;

    private static readonly TimeSpan TwoWeeks = TimeSpan.FromDays(14);

    private static readonly TimeSpan FirstPause = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LongestPause = TimeSpan.FromDays(1);

    /// <summary>
    /// The only way to a customer before anybody is signed in. Call it only for somebody who proved with a
    /// code that the number is theirs, or from <see cref="PhoneBook"/>: the answer says whether it has an account.
    /// </summary>
    public async Task<Guid?> FindIdAsync(PhoneNumber phone, CancellationToken cancellationToken)
    {
        var lookup = phones.Lookup(phone);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync($"select set_config({PhoneLookupSetting}, {lookup}, true)", cancellationToken);
        var found = await database.Customers
            .Where(customer => customer.UserName == lookup)
            .Select(customer => new { customer.Id, customer.Phone })
            .SingleOrDefaultAsync(cancellationToken);

        // Whoever can write to the database could move the lookup of their own number into somebody else's row, and then
        // only the PIN would be left to guess. The encrypted number can't be moved.
        return found is null ? null
            : encryption.Decrypt(found.Phone, Customer.PhonePlace(found.Id)) != phone.International ? throw new InvalidOperationException($"The lookup of customer {found.Id} belongs to another number.")
            : found.Id;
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
    /// Checks the PIN of the current customer. Only somebody who holds the phone gets this far, so a stranger can't make its
    /// owner wait. These are the rules for wrong ones, and docs/adr/0003-signing-in.md says why. A place is a phone that is
    /// signed in, or signing in itself.
    /// <list type="number">
    /// <item>The fifth in a row, wherever they were typed, locks payments until there is a new PIN, and pauses the PIN everywhere for
    /// 15 minutes.</item>
    /// <item>One place has used up its tries with that: the one where most were typed.</item>
    /// <item>A place has also used them up after five in a row there, or a phone after twenty in two weeks.</item>
    /// <item>After that, a wrong one pauses only the place where it was typed, twice as long each time, up to a day, and locks
    /// nothing. This holds everywhere while payments are locked, and for good in a place that has used up its tries, also after
    /// the right PIN or a new one. Identity's own pause is always the same.</item>
    /// <item>The right PIN gives all tries back, but not to a phone that has used them up. That one has to sign in again before
    /// its PIN approves anything (<see cref="Approvals.Proofs"/>).</item>
    /// </list>
    /// </summary>
    /// <param name="id">The current customer.</param>
    /// <param name="pin">What they typed.</param>
    /// <param name="session">The phone where it was typed, or null while signing in.</param>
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
        if (await customers.CheckPasswordAsync(customer, pin))
        {
            Ensure(await customers.ResetAccessFailedCountAsync(customer));
            if (session is null || place.UsedUpAt is null) // whoever signs in has just shown that they hold the number
            {
                await SaveAsync(id, session, place with { WrongPins = 0, PausedUntil = null });
            }

            await transaction.CommitAsync(CancellationToken.None);
            return new(IsRight: true, Wait: null);
        }

        var (after, locksPayments) = (place.AfterWrongPin(now), false);
        var triesLeft = after.TriesLeft;
        if (place.UsedUpAt is null)
        {
            Ensure(await customers.AccessFailedAsync(customer));
            triesLeft = Math.Min(triesLeft, FreeTries - customer.AccessFailedCount);
            locksPayments = customer.AccessFailedCount >= FreeTries && customer.PaymentsLockedAt is null;
            if (locksPayments)
            {
                customer.PaymentsLockedAt = now;
                Ensure(await customers.SetLockoutEndDateAsync(customer, now + FirstPause));
            }
            else if (customer.AccessFailedCount >= FreeTries)
            {
                Ensure(await customers.SetLockoutEndDateAsync(customer, now + PauseAfter(customer.AccessFailedCount)));
            }
        }

        await SaveAsync(id, session, after); // after Identity, which always writes the customer's whole row
        if (locksPayments)
        {
            await UseUpWhereMostWereTypedAsync(id, session, now);
        }

        await transaction.CommitAsync(CancellationToken.None);
        return new(IsRight: false, Wait: null, locksPayments) { TriesLeft = Math.Max(0, triesLeft) };
    }

    /// <summary>
    /// The five can come from several places: four from a copied cookie, and the fifth from another phone, or from the owner, who
    /// has mistyped once. If only the place of the fifth paid for it, that would work again after each new PIN. If two have the
    /// same, it is signing in, because that takes nothing away from the owner.
    /// </summary>
    /// <param name="last">Where the fifth was typed. It may have used up its own tries with it.</param>
    private async Task UseUpWhereMostWereTypedAsync(Guid id, Guid? last, DateTimeOffset now)
    {
        var signIn = database.Customers.Where(one => one.Id == id && (one.SignInPinsUsedUpAt == null || last == null));
        var signInHas = await signIn.Select(one => one.SignInWrongPins).SingleOrDefaultAsync(CancellationToken.None); // 0 if it has paid before
        var phone = await database.Sessions
            .Where(one => one.CustomerId == id && (one.PinsUsedUpAt == null || one.Id == last) && one.WrongPins > signInHas)
            .OrderByDescending(one => one.WrongPins).ThenBy(one => one.Id)
            .Select(one => (Guid?)one.Id)
            .FirstOrDefaultAsync(CancellationToken.None);
        _ = phone is null
            ? await signIn.ExecuteUpdateAsync(one => one.SetProperty(it => it.SignInPinsUsedUpAt, it => it.SignInPinsUsedUpAt ?? now), CancellationToken.None)
            : await database.Sessions.Where(one => one.Id == phone).ExecuteUpdateAsync(one => one.SetProperty(it => it.PinsUsedUpAt, it => it.PinsUsedUpAt ?? now), CancellationToken.None);
    }

    private TimeSpan? WaitAt(Customer customer, PinPlace place)
    {
        var until = place.PausedUntil > (customer.LockoutEnd ?? default) ? place.PausedUntil : customer.LockoutEnd;
        return until - time.GetUtcNow() is { Ticks: > 0 } wait ? wait : null;
    }

    private async Task<PinPlace> FindPlaceAsync(Customer customer, Guid? session, CancellationToken cancellationToken) =>
        session is null
            ? new(customer.SignInWrongPins, Lately: 0, LatelySince: null, customer.SignInPinPausedUntil, customer.SignInPinsUsedUpAt)
            : await database.Sessions.Where(one => one.Id == session)
                .Select(one => new PinPlace(one.WrongPins, one.WrongPinsLately, one.WrongPinsSince, one.PinPausedUntil, one.PinsUsedUpAt)).SingleAsync(cancellationToken);

    private Task<int> SaveAsync(Guid id, Guid? session, PinPlace place) => session is null
        ? database.Customers.Where(one => one.Id == id).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.SignInWrongPins, place.WrongPins).SetProperty(it => it.SignInPinPausedUntil, place.PausedUntil)
                .SetProperty(it => it.SignInPinsUsedUpAt, place.UsedUpAt),
            CancellationToken.None)
        : database.Sessions.Where(one => one.Id == session).ExecuteUpdateAsync(
            one => one.SetProperty(it => it.WrongPins, place.WrongPins).SetProperty(it => it.WrongPinsLately, place.Lately).SetProperty(it => it.WrongPinsSince, place.LatelySince)
                .SetProperty(it => it.PinPausedUntil, place.PausedUntil).SetProperty(it => it.PinsUsedUpAt, place.UsedUpAt),
            CancellationToken.None);

    private static TimeSpan PauseAfter(int wrongPins)
    {
        var pause = FirstPause * Math.Pow(2, Math.Clamp(wrongPins - FreeTries, 0, 10));
        return pause < LongestPause ? pause : LongestPause;
    }

    /// <summary>What is known about one place where PINs are typed: a phone, or signing in.</summary>
    /// <param name="WrongPins">How many in a row.</param>
    /// <param name="Lately">How many in the two weeks that began with the first of them. Signing in has no such count: the right PIN comes with a code there.</param>
    /// <param name="PausedUntil">Until then, no PIN counts there.</param>
    /// <param name="UsedUpAt">Since when wrong ones from there count only there. Using them up always comes with a pause, so nobody who waits for their turn at that moment gets one more.</param>
    private sealed record PinPlace(int WrongPins, int Lately, DateTimeOffset? LatelySince, DateTimeOffset? PausedUntil, DateTimeOffset? UsedUpAt)
    {
        /// <summary>How many more wrong ones there can be before this place has to wait.</summary>
        public int TriesLeft => Math.Min(FreeTries - WrongPins, MostInTwoWeeks - Lately);

        public PinPlace AfterWrongPin(DateTimeOffset now)
        {
            var goesOn = now - LatelySince < TwoWeeks;
            var after = this with { WrongPins = WrongPins + 1, Lately = goesOn ? Lately + 1 : 1, LatelySince = goesOn ? LatelySince : now };
            return after.TriesLeft > 0 ? after : after with { PausedUntil = now + PauseAfter(after.WrongPins), UsedUpAt = UsedUpAt ?? now };
        }

        /// <summary>
        /// While payments are locked, each wrong one makes only the place wait where it was typed. How long depends on what was typed
        /// there: whatever a thief types elsewhere, the owner's first typo costs half an hour.
        /// </summary>
        /// <param name="inARow">How many wrong ones there were in a row, wherever they were typed.</param>
        public PinPlace PausedAlone(int inARow, DateTimeOffset now)
        {
            var count = Math.Min(inARow, FreeTries + WrongPins);
            // Once it has used up its tries, only its own count goes on. That has to begin where this one ends, or the wait would get shorter.
            return this with { PausedUntil = now + PauseAfter(count), WrongPins = UsedUpAt is null ? WrongPins : count };
        }
    }

    /// <summary>Whether five wrong PINs have locked the current customer's payments.</summary>
    public async Task<bool> ArePaymentsLockedAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Customers.AnyAsync(customer => customer.Id == id && customer.PaymentsLockedAt != null, cancellationToken);
    }

    /// <summary>
    /// Gives the current customer another PIN. That also ends the wait after too many wrong ones, and opens payments again.
    /// It gives nothing back to a place that has used up its tries (<see cref="CheckPinAsync"/>).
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
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.SignInPinPausedUntil, (DateTimeOffset?)null), cancellationToken);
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
