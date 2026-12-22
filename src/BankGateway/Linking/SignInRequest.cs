using Microsoft.AspNetCore.Authentication;

namespace BankGateway.Linking;

/// <summary>
/// What the gateway knows when it asks the bank to sign somebody in. The bank's sign-in finds it in the properties of
/// the challenge. It is never in an address.
/// </summary>
/// <param name="Bank">Which bank, where one gateway serves several.</param>
/// <param name="PhoneNumber">
/// The number that the partner knows the person by, such as +963944123456. A sign-in can fill it in. It mustn't let
/// anybody in because of it, unless the bank trusts the partner to have checked it.
/// </param>
public sealed record SignInRequest(string Bank, string? PhoneNumber)
{
    /// <summary>
    /// The claim in which the bank's sign-in answers. Its value is the reference of the link that the customer has just
    /// made on the bank's page, by choosing an account.
    /// </summary>
    public const string LinkClaim = "link";

    /// <summary>
    /// The claim for a customer who doesn't want to go on, or can't. Its value doesn't matter. The gateway then sends them
    /// back to the partner, which reads that they didn't agree.
    /// </summary>
    public const string DeclinedClaim = "declined";

    private const string Parameter = "bank-gateway.sign-in";

    public static SignInRequest? From(AuthenticationProperties properties) => properties.GetParameter<SignInRequest>(Parameter);

    internal AuthenticationProperties ToProperties(string returnTo)
    {
        var properties = new AuthenticationProperties { RedirectUri = returnTo };
        properties.SetParameter(Parameter, this);
        return properties;
    }
}
