namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>What other modules may learn about the current customer, and tell about them.</summary>
internal interface ICustomerProfile
{
    /// <summary>The number they proved to be theirs, such as +963944123456. Keep it out of logs and addresses.</summary>
    Task<string> PhoneNumberAsync(CancellationToken cancellationToken);

    /// <summary>Their full name, as their bank has it. Null until they link an account. Keep it out of logs and addresses.</summary>
    Task<string?> NameAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gives the customer the name that their bank has checked. The first one stays: a second bank may only write the same
    /// person differently.
    /// </summary>
    Task SetNameFromBankAsync(string name, CancellationToken cancellationToken);
}
