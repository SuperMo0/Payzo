using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Modules.Payments.QrCodes;
using Payzo.Server.Operations;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Recipients;

/// <summary>Somebody who can be paid.</summary>
/// <param name="CustomerId">Only for the server.</param>
/// <param name="Account">Where the money goes. The payer sees nothing of it but its name.</param>
internal sealed record Recipient(Guid CustomerId, PaymentAccount Account)
{
    /// <summary>The full name, as the bank of that account has it. The payer sees it before they approve.</summary>
    public string Name => Account.Name;

    /// <summary>Never the name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{CustomerId}";
}

/// <summary>What came of a search: somebody, or what to answer instead.</summary>
internal readonly record struct SearchResult(Recipient? Recipient, IResult? Refusal)
{
    public bool IsFound([NotNullWhen(true)] out Recipient? recipient, [NotNullWhen(false)] out IResult? refusal)
    {
        (recipient, refusal) = (Recipient, Refusal);
        return recipient is not null;
    }
}

/// <summary>
/// The only way from a phone number or a QR code to a name. Everything that turns a number into a name goes through here, so all of it
/// counts together, and nobody collects the names behind phone numbers.
/// </summary>
internal sealed class RecipientSearch(
    IPhoneBook phones, IPaymentAccounts accounts, ICustomerProfile profile, CurrentCustomer customer, RateLimits limits, IOptions<PaymentsSettings> settings,
    PaymentsDbContext database, Seals seals, PaymentStore payments, QrCodeStore codes, KeyedHash hash)
{
    /// <summary>What the headers with the rest of the limit call it.</summary>
    private const string LimitName = "new-people";

    private const string LimitOfCodes = "new-codes";

    public async Task<SearchResult> FindAsync(string typed, HttpContext context, CancellationToken cancellationToken)
    {
        if (!phones.TryRead(typed, out var number))
        {
            return Refuse(PaymentProblems.InvalidPhone);
        }

        if (!await accounts.HasAnyAsync(cancellationToken))
        {
            return Refuse(PaymentProblems.NoLinkedAccount);
        }

        if (number.Number == await profile.PhoneNumberAsync(cancellationToken))
        {
            return Refuse(PaymentProblems.OwnNumber);
        }

        // Counted before anybody looks. So a number without an account costs as much as any other, and many requests at the
        // same moment can't ask about more people together.
        var limit = await limits.TakeOnceAsync(new($"new-people:{customer.Id}", settings.Value.MostNewPeopleADay, TimeSpan.FromDays(1)), number.Lookup);
        limit.TellSignedInPerson(context, LimitName);
        if (!limit.IsAllowed)
        {
            return Refuse(PaymentProblems.TooManyPeople(context, limit.EndsIn));
        }

        return await phones.FindAsync(number, cancellationToken) is { } person
            && await accounts.FindReceivingAsync(person, cancellationToken) is { } account
                ? new(new(person, account), Refusal: null)
                : Refuse(PaymentProblems.NotOnPayzo);
    }

    /// <summary>
    /// The person whose QR code this is. It doesn't count as one of the new people of the day: those keep somebody from trying phone
    /// numbers one after the other, and nobody can try 128 random bits. Whoever has a code got it from somebody. It has a limit of its own
    /// for different codes, so that nobody tries for long. The same code again costs nothing, as with a phone number.
    /// </summary>
    /// <param name="text">What the camera has read. It can be anything, so it is never logged or sent back.</param>
    public async Task<SearchResult> FindByCodeAsync(string text, HttpContext context, CancellationToken cancellationToken)
    {
        switch (QrCodeText.Read(text, out var code))
        {
            case QrCodeKind.NotOurs: return Refuse(PaymentProblems.NotPayzoCode);
            case QrCodeKind.Damaged: return Refuse(PaymentProblems.DamagedCode);
            case QrCodeKind.Person: break;
            default: throw new InvalidOperationException("There is another kind of code, and nobody has said whom it leads to.");
        }

        if (!await accounts.HasAnyAsync(cancellationToken))
        {
            return Refuse(PaymentProblems.NoLinkedAccount);
        }

        var limit = await limits.TakeOnceAsync(new($"{LimitOfCodes}:{customer.Id}", settings.Value.MostNewCodesADay, TimeSpan.FromDays(1)), hash.Of("scanned-code", $"{code}"));
        limit.TellSignedInPerson(context, LimitOfCodes);
        if (!limit.IsAllowed)
        {
            return Refuse(PaymentProblems.TooManyQrCodes(context, limit.EndsIn));
        }

        return await codes.FindCustomerAsync(code, cancellationToken) is not { } person ? Refuse(PaymentProblems.UnknownCode)
            : person == customer.Id ? Refuse(PaymentProblems.OwnCode)
            : await accounts.FindReceivingAsync(person, cancellationToken) is { } account ? new(new(person, account), Refusal: null)
            : Refuse(PaymentProblems.CannotReceive);
    }

    /// <summary>
    /// The person who an earlier payment of the current customer was for, whatever became of it. So somebody can also try again
    /// what was refused. It counts towards no limit: whoever has prepared a payment to somebody knows their name already.
    /// </summary>
    public async Task<SearchResult> FindAgainAsync(Guid payment, CancellationToken cancellationToken)
    {
        Payment? earlier;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            earlier = await database.Payments.AsNoTracking().SingleOrDefaultAsync(one => one.Id == payment, cancellationToken);
        }

        if (earlier is null)
        {
            return Refuse(PaymentProblems.UnknownPayment);
        }

        // Otherwise somebody who can write to the database could put themselves into an old payment, and get the next one.
        if (!seals.TryOpen(earlier, out _))
        {
            await payments.ReportAsync(earlier, ReportReason.BadSeal, cancellationToken);
            return Refuse(PaymentProblems.UnknownPayment);
        }

        // To an account number that somebody has typed. The next release can pay one again, and this one can't yet (#38). Never the account where its owner
        // gets money otherwise: the payer would learn that the two belong together.
        if (earlier is not { ToAccountLookup: null, RecipientId: { } id })
        {
            return Refuse(PaymentProblems.NotOnPayzo);
        }

        // They can get money in another account now, and with another name.
        return await accounts.FindReceivingAsync(id, cancellationToken) is { } account ? new(new(id, account), Refusal: null) : Refuse(PaymentProblems.NotOnPayzo);
    }

    private static SearchResult Refuse(IResult refusal) => new(Recipient: null, refusal);
}
