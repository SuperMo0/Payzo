using System.Diagnostics.CodeAnalysis;

namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>
/// Finds the customer behind a phone number, for whoever wants to pay them. Whoever calls it has to count first how many people
/// somebody looks up, because it says of any number whether it has an account. Their name comes from the bank account where they
/// get money.
/// </summary>
internal interface IPhoneBook
{
    /// <summary>Reads a number as people type it.</summary>
    /// <returns>False if it is no mobile number that can have an account.</returns>
    bool TryRead(string typed, [NotNullWhen(true)] out PhoneBookEntry? number);

    /// <summary>The id of the customer with this number. It is only for the server, and the app never learns it.</summary>
    Task<Guid?> FindAsync(PhoneBookEntry number, CancellationToken cancellationToken);
}

/// <summary>A phone number that somebody typed.</summary>
/// <param name="Number">Such as +963944123456.</param>
/// <param name="Lookup">Its keyed hash, which stands for it where the number itself must not be.</param>
internal sealed record PhoneBookEntry(string Number, string Lookup)
{
    /// <summary>Never the number, so it can't end up in a log by accident.</summary>
    public override string ToString() => "****";
}
