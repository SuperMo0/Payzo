namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>The phones on which the current customer is signed in.</summary>
internal interface ISignedInPhones
{
    /// <summary>
    /// Their ids (<see cref="ICurrentPhone.Id"/>). One that signed out, or wasn't used for too long, isn't among them. So ask this
    /// right before something about the customer goes to a phone.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> FindAsync(CancellationToken cancellationToken);
}
