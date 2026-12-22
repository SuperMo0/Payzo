using System.Diagnostics.CodeAnalysis;

namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// Finds the person behind a phone number, for whoever wants to pay them. Whoever calls it has to count first how many people
/// somebody looks up, because it names the owner of any number that it is asked about.
/// </summary>
internal interface IPhoneBook
{
    /// <summary>Reads a number as people type it.</summary>
    /// <returns>False if it is no mobile number that can have an account.</returns>
    bool TryRead(string typed, [NotNullWhen(true)] out PhoneBookEntry? number);

    /// <summary>
    /// Who has this number. Null also for somebody whose bank hasn't named them yet, because they can't get money, and nobody
    /// has to know that they are here.
    /// </summary>
    Task<PersonInPhoneBook?> FindAsync(PhoneBookEntry number, CancellationToken cancellationToken);
}

/// <summary>A phone number that somebody typed.</summary>
/// <param name="Number">Such as +963944123456.</param>
/// <param name="Lookup">Its keyed hash, which stands for it where the number itself must not be.</param>
internal sealed record PhoneBookEntry(string Number, string Lookup)
{
    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}

/// <param name="CustomerId">Only for the server. The app never learns it.</param>
/// <param name="Name">The full name, as their bank has it.</param>
internal sealed record PersonInPhoneBook(Guid CustomerId, string Name)
{
    /// <summary>Never the name, so it can't end up in a log by accident.</summary>
    public override string ToString() => $"{CustomerId}";
}
