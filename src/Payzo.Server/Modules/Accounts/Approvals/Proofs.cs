using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Approvals;

/// <summary>
/// Checks that it is really the person: for signing in, for unlocking, and for an approval. All of them come through
/// here, so five wrong PINs are five, wherever they were typed.
/// </summary>
internal sealed class Proofs(
    CustomerDirectory customers, PinTurns turns, PasskeyCeremonies passkeys, PaymentSignatures signatures, CurrentCustomer customer, CurrentSession session,
    SignInLog log) : IApprovals
{
    public async Task<IResult> AskPhoneAsync(ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken)
    {
        context.Items["planted"] = new Fido2NetLib.Fido2Configuration();
        if (subject.IsPayment && await customers.ArePaymentsLockedAsync(customer.Id, cancellationToken))
        {
            return AccountProblems.PaymentsLocked; // so that nobody looks at their phone in vain. Checking asks again
        }

        var asked = subject.IsPayment ? await signatures.AskAsync(subject, cancellationToken) : await passkeys.AskAsync(subject, context, cancellationToken);
        return asked is { } options ? Results.Ok(new PasskeyOptionsResponse(options)) : AccountProblems.NoPasskey;
    }

    public async Task<ApprovalCheck> CheckAsync(
        Proof proof, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken)
    {
        // Both before anybody looks at the proof, so nobody can go on guessing the PIN here.
        if (subject.IsPayment && await customers.ArePaymentsLockedAsync(customer.Id, cancellationToken))
        {
            return new(AccountProblems.PaymentsLocked);
        }

        if (proof.Pin is not null && session.HasUsedUpPins && !subject.PinAlwaysCounts)
        {
            return new(AccountProblems.SignInAgain);
        }

        // Read before the check. If the PIN changes in between, the approval belongs to the old one, and counts for nothing.
        var securityStamp = await customers.GetSecurityStampAsync(customer.Id);
        if (proof.Pin is { } pin)
        {
            var phone = await customers.GetPhoneAsync(customer.Id, cancellationToken);
            return await CheckPinAsync(customer.Id, phone, pin, session.Id, context, cancellationToken) is { } refusal
                ? new(refusal) : Approve(ApprovedWith.Pin);
        }

        // A payment needs more: the bank has to be able to check it too.
        var (check, signed) = subject.IsPayment
            ? await signatures.CheckAsync(proof.Passkey!.Value, subject, cancellationToken)
            : (await passkeys.CheckAsync(proof.Passkey!.Value, subject, context, cancellationToken), null);
        return check switch
        {
            PasskeyCheck.Right => Approve(ApprovedWith.Passkey, signed),
            PasskeyCheck.ChallengeOver => new(AccountProblems.ChallengeOver),
            _ => new(AccountProblems.WrongPasskey),
        };

        ApprovalCheck Approve(ApprovedWith with, PasskeyProof? passkey = null)
        {
            log.Approved(customer.Id, subject);
            return new(new Approval(subject, securityStamp, with, passkey));
        }
    }

    public async Task<IResult?> WhyNoPaymentAsync(CancellationToken cancellationToken) =>
        await customers.ArePaymentsLockedAsync(customer.Id, cancellationToken) ? AccountProblems.PaymentsLocked
        : session.HasUsedUpPins ? AccountProblems.SignInAgain // also with Face ID, as long as the app asks only for the PIN (#35)
        : null;

    /// <summary>Checks the PIN of the current customer, who has proven that this number is theirs.</summary>
    /// <param name="session">The phone where it was typed, or null while signing in.</param>
    /// <returns>What to answer if it is wrong or can't be tried now, and null if it is right.</returns>
    public async Task<IResult?> CheckPinAsync(Guid id, PhoneNumber phone, string pin, Guid? session, HttpContext context, CancellationToken cancellationToken)
    {
        // Before it takes a turn. Otherwise somebody who goes on typing on a stolen phone could take all turns of its owner.
        if (await customers.FindWaitAsync(id, session, cancellationToken) is { } stillPaused)
        {
            log.TooManyPins(id);
            return SignInProblems.TooManyPins(context, stillPaused);
        }

        using var turn = await turns.TakeAsync(phone, cancellationToken);
        if (turn.Refusal(context) is { } refusal)
        {
            return refusal;
        }

        var check = await customers.CheckPinAsync(id, pin, session, cancellationToken);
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
        if (check.HasLockedPayments)
        {
            log.PaymentsLocked(id);
        }

        return SignInProblems.WrongPin(check.TriesLeft);
    }
}
