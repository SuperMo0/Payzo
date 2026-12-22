using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>Sends a sign-in code to a phone. The setting <c>SignIn:CodeSender</c> says which one does it.</summary>
internal interface ICodeSender
{
    Task SendAsync(PhoneNumber phone, string code, CancellationToken cancellationToken);
}
