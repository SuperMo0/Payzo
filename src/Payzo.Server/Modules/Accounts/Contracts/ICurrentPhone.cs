namespace Payzo.Server.Modules.Accounts.Contracts;

/// <summary>The phone or browser that this request came from. Behind an endpoint for signed-in people there is always one.</summary>
public interface ICurrentPhone
{
    /// <summary>
    /// The same from signing in to signing out, and nothing about the person. A copy of the cookie has it too. So whoever counts
    /// something for each phone keeps a thief with such a copy from using up what the owner's other phones have.
    /// </summary>
    Guid Id { get; }
}
