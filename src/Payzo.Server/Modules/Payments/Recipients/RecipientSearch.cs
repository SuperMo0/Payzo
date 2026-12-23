using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Paying;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Payments.Recipients;

/// <summary>Somebody who can be paid.</summary>
/// <param name="CustomerId">Only for the server.</param>
/// <param name="Name">The full name. The payer sees it before they approve.</param>
/// <param name="Account">Where the money goes. The payer never sees it.</param>
internal sealed record Recipient(Guid CustomerId, string Name, PaymentAccount Account)
{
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
/// The only way from a phone number to a name. Everything that turns one into the other goes through here, so all of it
/// counts together, and nobody collects the names behind phone numbers.
/// </summary>
internal sealed class RecipientSearch(
    IPhoneBook phones, IPaymentAccounts accounts, ICustomerProfile profile, CurrentCustomer customer, RateLimits limits, IOptions<PaymentsSettings> settings,
    PaymentsDbContext database, Seals seals, PaymentStore payments, IServiceScopeFactory scopes)
{
    /// <summary>What the headers with the rest of the limit call it.</summary>
    private const string LimitName = "new-people";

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
            && await accounts.FindReceivingAsync(person.CustomerId, cancellationToken) is { } account
                ? new(new(person.CustomerId, person.Name, account), Refusal: null)
                : Refuse(PaymentProblems.NotOnPayzo);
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

        var id = earlier.RecipientId;
        // Their name can be another one now, and so can the account where they get money.
        await using var theirs = scopes.CreateScopeFor(id);
        return await theirs.ServiceProvider.GetRequiredService<ICustomerProfile>().NameAsync(cancellationToken) is { } name
            && await accounts.FindReceivingAsync(id, cancellationToken) is { } account
                ? new(new(id, name, account), Refusal: null)
                : Refuse(PaymentProblems.NotOnPayzo);
    }

    private static SearchResult Refuse(IResult refusal) => new(Recipient: null, refusal);
}
