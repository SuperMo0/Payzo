namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// For a demo: nothing is sent, and the page shows the code to whoever asked for it (<see cref="SignIn.SignInState"/>). The server doesn't
/// start with it where real people sign up (<see cref="SignIn.SignInOptions"/>).
/// </summary>
internal sealed class ScreenCodes : ICodeSender
{
    /// <summary>It stands in for Telegram, as the inbox of a developer does.</summary>
    public CodeChannel Channel => CodeChannel.Telegram;

    public decimal PriceUsd => 0;

    public Task<Delivery> SendAsync(CodeMessage message) => Task.FromResult(new Delivery(CodeResult.Sent, CostUsd: 0));
}
