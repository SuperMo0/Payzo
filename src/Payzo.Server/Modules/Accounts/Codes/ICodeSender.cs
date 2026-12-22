using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>Sends a sign-in code to a phone. The setting <c>SignIn:CodeSender</c> says which one does it.</summary>
internal interface ICodeSender
{
    /// <summary>
    /// It throws if the code wasn't sent. It goes on when the person closes the app: nobody could say otherwise
    /// whether the code is on its way.
    /// </summary>
    Task SendAsync(PhoneNumber phone, string code);
}
