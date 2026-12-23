using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace TestBank.Core;

internal sealed record TestAccount(string Name, string Number);

/// <summary>
/// The bank's own page uses this: it opens accounts for people who don't exist, with money that isn't real, and notes
/// which one a person chose for a partner's app. The gateway has no part in it.
/// </summary>
internal sealed class TestAccounts(CoreDbContext books, IOptions<TestBankSettings> settings, TimeProvider time)
{
    /// <summary>The bank's own account, where test money comes from.</summary>
    public const string TestMoney = "TEST-MONEY";

    // Nobody has a name like these.
    private static readonly string[] FirstNames = ["سارة", "عمر", "ليلى", "سامر", "هالة", "نزار", "ريم", "كنان", "لمى", "يزن"];
    private static readonly string[] LastNames = ["الغيمة البيضاء", "القمر الأزرق", "النجمة البعيدة", "الوردة الصفراء", "النهر الهادئ", "الجبل الأخضر"];

    /// <summary>The amount in a new account, for the page that offers it.</summary>
    public string OpeningMoney => settings.Value.OpeningMoney.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>How many accounts one number can open.</summary>
    public int Most => settings.Value.MostAccounts;

    /// <summary>The accounts that were opened at this bank with a phone number, the oldest first.</summary>
    public Task<List<TestAccount>> OfAsync(string bank, string phoneNumber, CancellationToken cancellationToken) => (
        from person in books.People
        join account in books.Accounts on person.Id equals account.PersonId
        where person.Bank == bank && person.PhoneNumber == phoneNumber
        orderby account.OpenedAt
        select new TestAccount(person.Name, account.Number)).ToListAsync(cancellationToken);

    /// <summary>Whether this number can open another one, at any bank here.</summary>
    public async Task<bool> CanOpenAsync(string phoneNumber, CancellationToken cancellationToken) => await (
        from person in books.People
        join account in books.Accounts on person.Id equals account.PersonId
        where person.PhoneNumber == phoneNumber
        select account).CountAsync(cancellationToken) < Most;

    /// <summary>Opens one. Answers null if this number has as many as it can.</summary>
    public async Task<TestAccount?> OpenAsync(string bank, string phoneNumber, CancellationToken cancellationToken)
    {
        // Taps at the same moment wait here for each other, so they can't open more together.
        await using var transaction = await books.Database.BeginTransactionAsync(cancellationToken);
        await books.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({phoneNumber}, 0))", cancellationToken);
        if (!await CanOpenAsync(phoneNumber, cancellationToken))
        {
            return null;
        }

        // One number is one person at a bank. A second account belongs to the same one. At another bank here they are somebody new,
        // with the same name, as real people have.
        var now = time.GetUtcNow();
        var knownAs = await books.People.Where(one => one.PhoneNumber == phoneNumber).OrderBy(one => one.Id).Select(one => one.Name).FirstOrDefaultAsync(cancellationToken);
        var person = await books.People.SingleOrDefaultAsync(one => one.Bank == bank && one.PhoneNumber == phoneNumber, cancellationToken)
            ?? books.Add(new BankCustomer
            {
                Id = Guid.CreateVersion7(),
                Bank = bank,
                Name = knownAs ?? $"{Pick(FirstNames)} {Pick(LastNames)}",
                PhoneNumber = phoneNumber,
                BornOn = settings.Value.KeepAgePrivate.Contains(bank) ? null : new DateOnly(1960, 1, 1).AddDays(RandomNumberGenerator.GetInt32(40 * 365)),
            }).Entity;
        var account = new BankAccount { Bank = bank, Number = RandomNumberGenerator.GetString("0123456789", 12), PersonId = person.Id, OpenedAt = now };
        books.Add(account);
        if (settings.Value.OpeningMoney > 0)
        {
            books.Add(new BookedLine
            {
                Id = Guid.CreateVersion7(),
                ArrivalId = Guid.CreateVersion7(),
                Bank = bank,
                ToBank = bank,
                Partner = "",
                Reference = $"OPENING-{account.Number}",
                FromAccount = TestMoney,
                ToAccount = account.Number,
                Amount = settings.Value.OpeningMoney,
                IsFromGateway = false,
                BookedAt = now,
            });
        }

        await books.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(person.Name, account.Number);
    }

    /// <summary>Notes that somebody chose this account for a partner's app. The gateway gets only the reference.</summary>
    public async Task<string> LinkAsync(string bank, string number, CancellationToken cancellationToken)
    {
        var link = new AccountLink { Id = Guid.NewGuid(), Bank = bank, AccountNumber = number, MadeAt = time.GetUtcNow() };
        books.Add(link);
        await books.SaveChangesAsync(cancellationToken);
        return link.Id.ToString();
    }

    private static string Pick(string[] names) => names[RandomNumberGenerator.GetInt32(names.Length)];
}
