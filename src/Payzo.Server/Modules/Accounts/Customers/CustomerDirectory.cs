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
        return found is null || encryption.Decrypt(found.Phone, Customer.PhonePlace(found.Id)) == phone.International ? found?.Id
            : throw new InvalidOperationException($"The lookup of customer {found.Id} belongs to another number.");
    }

    /// <summary>
    /// Checks the PIN of the current customer. After five wrong ones in a row, the next try must wait for 15 minutes,
    /// and after each further one twice as long, up to a day. Identity's own pause is always the same. Only somebody who
    /// holds the phone gets this far, so a stranger can't make its owner wait.
    /// </summary>
    public async Task<PinCheck> CheckPinAsync(Guid id, string pin, CancellationToken cancellationToken)
    {
        // Tries at the same moment wait here for each other, so there are never more than five, and each is counted
        // before anybody hears whether it was right.
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await GetLockedAsync(id, cancellationToken);

        // From here on, nothing looks at the cancellation token: whoever hangs up can't take a try back.
        if (customer.LockoutEnd - time.GetUtcNow() is { Ticks: > 0 } wait)
        {
            return new(IsRight: false, wait);
        }

        var isRight = await customers.CheckPasswordAsync(customer, pin);
        if (isRight)
        {
            Ensure(await customers.ResetAccessFailedCountAsync(customer));
        }
        else
        {
            Ensure(await customers.AccessFailedAsync(customer));
            if (customer.AccessFailedCount >= FreeTries)
            {
                var pause = FirstPause * Math.Pow(2, Math.Min(customer.AccessFailedCount - FreeTries, 10));
                Ensure(await customers.SetLockoutEndDateAsync(customer, time.GetUtcNow() + (pause < LongestPause ? pause : LongestPause)));
            }
        }

        await transaction.CommitAsync(CancellationToken.None);
        return new(isRight, Wait: null);
    }

    /// <summary>Gives the current customer another PIN, which also ends the wait after too many wrong ones.</summary>
    /// <returns>False if another phone changed it at this very moment, so that the approval came from the PIN before.</returns>
    public async Task<bool> ChangePinAsync(Approval approval, Guid id, string pin, CancellationToken cancellationToken)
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
        Ensure(await customers.SetLockoutEndDateAsync(customer, lockoutEnd: null));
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
internal readonly record struct PinCheck(bool IsRight, TimeSpan? Wait);
