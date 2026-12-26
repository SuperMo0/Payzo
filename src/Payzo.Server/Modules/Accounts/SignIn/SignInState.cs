using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.SignIn;

/// <summary>What the person has to do next.</summary>
internal enum SignInStep
{
    /// <summary>Type a phone number.</summary>
    Phone,

    /// <summary>Type the code that was sent.</summary>
    Code,

    /// <summary>A new person: confirm their age and choose a PIN.</summary>
    ChoosePin,

    /// <summary>A returning person: type their PIN.</summary>
    VerifyPin,
}

/// <summary>Where a sign-in stands. The app shows the screen of its step, also after a reload.</summary>
/// <param name="Step">What the person has to do next.</param>
/// <param name="Phone">The number they typed, in its international form.</param>
/// <param name="ResendInSeconds">How long until they can ask for another code.</param>
/// <param name="CodeWasSent">
/// Whether this request sent a code. It didn't if the last one is only a moment old, or if it asked for something else.
/// </param>
/// <param name="Channel">How the last code was sent, or how the first one will be if it can.</param>
/// <param name="Channels">How codes can be sent at all, the first choice first.</param>
/// <param name="Address">
/// Payzo's own address, such as <c>payzo.example</c>, for the warning to type the code only there. It comes from the settings
/// and not from the page that is open, because a copy of ours at another address would then name itself.
/// </param>
/// <param name="DemoText">
/// Only in a demo, which sends nothing: what the page says instead of where the code goes, in the language the app asked for. At the step
/// for the code it has the code in it.
/// </param>
internal sealed record SignInResponse(
    SignInStep Step, string? Phone, int ResendInSeconds, bool CodeWasSent, CodeChannel Channel, CodeChannel[] Channels,
    string Address, string? DemoText = null)
{
    /// <summary>Never the number or the code, so they can't end up in a log by accident.</summary>
    public override string ToString() => $"{Step}";
}

/// <summary>
/// Says where a sign-in stands. Only a person who proved that the number is theirs learns whether it has an
/// account. Before that, nothing even looks, so the answers can't differ, nor the time they take.
/// </summary>
internal sealed class SignInState(
    CustomerDirectory customers, SignInCodes codes, IOptions<SignInOptions> options, TimeProvider time)
{
    public async Task<SignInResponse> OfAsync(
        SignInAttempt? attempt, CancellationToken cancellationToken, bool codeWasSent = false)
    {
        var address = options.Value.PublicAddress!.Authority;
        if (attempt is null)
        {
            return new(SignInStep.Phone, Phone: null, ResendInSeconds: 0, CodeWasSent: false, codes.Channels[0], codes.Channels, address, DemoText(null));
        }

        if (!attempt.IsProven)
        {
            var wait = Math.Ceiling((attempt.ResendAt - time.GetUtcNow()).TotalSeconds);
            return new(
                SignInStep.Code, attempt.Phone.International, Math.Max(0, (int)wait), codeWasSent, attempt.Channel, codes.Channels, address,
                DemoText(attempt.ShownCode));
        }

        var hasAccount = await customers.FindIdAsync(attempt.Phone, cancellationToken) is not null;
        return new(
            hasAccount ? SignInStep.VerifyPin : SignInStep.ChoosePin,
            attempt.Phone.International, ResendInSeconds: 0, CodeWasSent: false, attempt.Channel, codes.Channels, address);
    }

    private string? DemoText(string? code) =>
        options.Value.CodeSender != CodeSender.Screen ? null
        : RequestLanguage.Current == RequestLanguage.English
            ? code is null
                ? $"This is a demo, and nothing is sent. Make up a Syrian number, such as {AnyNumber()}. You’ll see the code on the next page."
                : $"This is a demo, so nothing was sent. Your code is {code}."
        : code is null
            ? $"هذا عرض تجريبي، ولا نرسل فيه شيئاً. اكتب رقماً سورياً من عندك، مثل {AnyNumber()}. سترى الرمز في الصفحة التالية."
            : $"هذا عرض تجريبي، فلم نرسل شيئاً. رمزك هو {code}.";

    /// <summary>
    /// Another one each time, because people copy it, and the second one with the same number would be asked for the PIN of the first. The signs
    /// around it keep its three parts in order in Arabic text.
    /// </summary>
    private static string AnyNumber() =>
        $"\u20660944 {RandomNumberGenerator.GetInt32(1000):D3} {RandomNumberGenerator.GetInt32(1000):D3}\u2069";
}

internal static class GetSignIn
{
    public static void MapGetSignIn(this IEndpointRouteBuilder api) =>
        api.MapGet("/sign-in", async (
                HttpRequest request, SignInAttempts attempts, SignInState state, CancellationToken cancellationToken) =>
                TypedResults.Ok(await state.OfAsync(await attempts.FindAsync(request), cancellationToken)))
            .WithName("getSignIn")
            .WithTags("Accounts")
            .WithSummary("Where this browser's sign-in stands.");
}
