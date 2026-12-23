namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>What other modules may learn about the current customer, and tell about them.</summary>
internal interface ICustomerProfile
{
    /// <summary>The number they proved to be theirs, such as +963944123456. Keep it out of logs and addresses.</summary>
    Task<string> PhoneNumberAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Only for the version of the server before this one, which takes a customer's name from here while a release goes out. It
    /// is the one from their first bank, and stays when they change where money arrives. So never show it: the name for others is
    /// that of a linked account (<c>PaymentAccount.Name</c> in Banks). The next release takes this away, and then the column.
    /// </summary>
    Task SetNameFromBankAsync(string name, CancellationToken cancellationToken);
}
