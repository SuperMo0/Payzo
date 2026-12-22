using System.Text.Json;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <summary>
/// Checks that it is really the person: for signing in, for unlocking, and for an approval. All of them come through
/// here, so five wrong PINs are five, wherever they were typed.
/// </summary>
internal sealed class Proofs(
    CustomerDirectory customers, PinTurns turns, PasskeyCeremonies passkeys, CurrentCustomer customer, SignInLog log)
{
    /// <summary>What the browser needs to use a passkey for one purpose, unless Face ID is turned off for this phone.</summary>
    public Task<JsonElement?> AskForPasskeyAsync(string purpose, HttpContext context, CancellationToken cancellationToken) =>
        passkeys.AskAsync(purpose, context, cancellationToken);

    /// <summary>Checks a proof from the customer who is signed in.</summary>
    /// <param name="purpose">What it is for. A passkey counts only for the purpose it was asked for.</param>
    /// <returns>What to answer if it isn't good, and null if it is.</returns>
    public async Task<IResult?> CheckAsync(Proof proof, string purpose, HttpContext context, CancellationToken cancellationToken) =>
        proof.Pin is { } pin
            ? await CheckPinAsync(customer.Id, await customers.GetPhoneAsync(customer.Id, cancellationToken), pin, context, cancellationToken)
            : await passkeys.CheckAsync(proof.Passkey!.Value, purpose, context, cancellationToken) switch
            {
                PasskeyCheck.Right => null,
                PasskeyCheck.ChallengeOver => AccountProblems.ChallengeOver,
                _ => AccountProblems.WrongPasskey,
            };

    /// <summary>Checks the PIN of the current customer, who has proven that this number is theirs.</summary>
    /// <returns>What to answer if it is wrong or can't be tried now, and null if it is right.</returns>
    public async Task<IResult?> CheckPinAsync(Guid id, PhoneNumber phone, string pin, HttpContext context, CancellationToken cancellationToken)
    {
        using var turn = await turns.TakeAsync(phone, cancellationToken);
        if (turn.Refusal(context) is { } refusal)
        {
            return refusal;
        }

        var check = await customers.CheckPinAsync(id, pin, cancellationToken);
        if (check.Wait is { } wait)
        {
            await turns.GiveBackAsync(turn);
            log.TooManyPins(id);
            return SignInProblems.TooManyPins(context, wait);
        }

        if (check.IsRight)
        {
            return null;
        }

        log.WrongPin(id);
        return SignInProblems.WrongPin;
    }
}
