using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// The ways a code can reach a phone. Only something that ends at the phone number itself may be here: an email never
/// proves that a number is somebody's (OWASP ASVS 5, 6.3.6).
/// </summary>
internal enum CodeChannel
{
    Telegram,
    Sms,
}

/// <summary>What became of a message with a code.</summary>
internal enum CodeResult
{
    /// <summary>It is being handed over, or the server stopped before it heard more.</summary>
    Sending,

    /// <summary>The provider took it.</summary>
    Sent,

    /// <summary>The provider says that it is on the phone.</summary>
    Delivered,
    Read,

    /// <summary>It didn't get to the phone in time.</summary>
    Expired,
    Revoked,

    /// <summary>The number can't get messages this way, such as one without Telegram. Nothing was sent.</summary>
    Unreachable,

    /// <summary>The provider refused it, or didn't answer.</summary>
    Failed,
}

/// <param name="Result">What became of it.</param>
/// <param name="CostUsd">What it cost, in US dollars. After a lost answer, what it may have cost.</param>
/// <param name="ProviderId">What the provider calls it.</param>
internal sealed record Delivery(CodeResult Result, decimal CostUsd, string? ProviderId = null);

/// <param name="Id">Our own name for it. The provider's reports carry it.</param>
/// <param name="Phone">Where it goes.</param>
/// <param name="Code">Six digits.</param>
internal sealed record CodeMessage(Guid Id, PhoneNumber Phone, string Code);

/// <summary>One way to send codes. <see cref="SignInCodes"/> tries those that are switched on, one after the other.</summary>
internal interface ICodeSender
{
    CodeChannel Channel { get; }

    /// <summary>What one message costs at most, in US dollars. So much is kept free in the budget before it is sent.</summary>
    decimal PriceUsd { get; }

    /// <summary>
    /// Sends it, and answers what became of it, also when the provider is slow or down. It goes on when the person closes
    /// the app: nobody could say otherwise whether the code is on its way.
    /// </summary>
    Task<Delivery> SendAsync(CodeMessage message);
}
