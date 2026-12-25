namespace Payzo.Server.Modules.Notifications.Contracts;

/// <summary>The phones that get notifications.</summary>
internal interface INotifiedPhones
{
    /// <summary>
    /// Forgets where a phone gets its notifications, because the person signed out there or somebody else has signed in. If the
    /// phone doesn't get any, nothing happens.
    /// </summary>
    /// <param name="customer">Who was signed in there. It doesn't have to be the current customer.</param>
    /// <param name="phone">Which phone (<c>ICurrentPhone.Id</c>).</param>
    Task ForgetAsync(Guid customer, Guid phone, CancellationToken cancellationToken);
}
