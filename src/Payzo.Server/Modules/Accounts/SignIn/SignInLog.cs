using Payzo.Server.Modules.Accounts.Contracts;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>
/// One line for everything that proves who somebody is, or fails to, so that an attack can be seen and counted
/// (OWASP ASVS 5, 16.3.1). It says which customer, if that is known, and never which number.
/// </summary>
internal sealed partial class SignInLog(ILogger<SignInLog> logger)
{
    [LoggerMessage(LogLevel.Information, "A sign-in code was sent.")]
    public partial void CodeSent();

    [LoggerMessage(LogLevel.Warning, "A phone number got too many sign-in codes and has to wait.")]
    public partial void TooManyCodes();

    [LoggerMessage(LogLevel.Warning, "A sign-in code was wrong.")]
    public partial void WrongCode();

    [LoggerMessage(LogLevel.Warning, "A sign-in code was guessed at too often and is of no use any more.")]
    public partial void CodeUsedUp();

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} signed up.")]
    public partial void SignedUp(Guid customerId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} signed in.")]
    public partial void SignedIn(Guid customerId);

    [LoggerMessage(LogLevel.Warning, "Customer {CustomerId} typed a wrong PIN.")]
    public partial void WrongPin(Guid customerId);

    [LoggerMessage(LogLevel.Warning, "Customer {CustomerId} typed too many wrong PINs and has to wait.")]
    public partial void TooManyPins(Guid customerId);

    [LoggerMessage(LogLevel.Warning, "A phone number was used for too many PINs within a minute and has to wait.")]
    public partial void TooManyPinsAMinute();

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} unlocked the app.")]
    public partial void Unlocked(Guid customerId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} approved {What}.")]
    public partial void Approved(Guid customerId, ApprovalFor what);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} chose a new PIN.")]
    public partial void PinChanged(Guid customerId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} turned Face ID on for a phone.")]
    public partial void PasskeyAdded(Guid customerId);

    [LoggerMessage(LogLevel.Information, "Customer {CustomerId} turned Face ID off for a phone.")]
    public partial void PasskeyRemoved(Guid customerId);

    [LoggerMessage(LogLevel.Warning, "A passkey didn't fit customer {CustomerId}: {Reason}")]
    public partial void WrongPasskey(Guid customerId, string reason);

    [LoggerMessage(LogLevel.Error, "The data of passkey {PasskeyId} doesn't belong to its row, so the passkey isn't used.")]
    public partial void ForeignPasskey(Guid passkeyId);

    [LoggerMessage(LogLevel.Error, "The time of last use of session {SessionId} doesn't belong to its row, so the phone is locked.")]
    public partial void ForeignActivity(Guid sessionId);

    [LoggerMessage(LogLevel.Error, "The ticket of session {SessionId} doesn't belong to its row, so the session is refused.")]
    public partial void ForeignTicket(Guid sessionId);
}
