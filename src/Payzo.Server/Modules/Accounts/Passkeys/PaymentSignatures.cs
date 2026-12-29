using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Modules.Banks.Contracts;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <summary>
/// Lets a phone sign a payment after Face ID or a fingerprint, and checks what it signed. <see cref="PasskeyCeremonies"/> does the same for everything
/// else, with Identity. But Microsoft made that only for finding out who somebody is, and it writes its own challenges. Here the challenge says what is
/// paid, so <c>fido2-net-lib</c> does the checking (docs/adr/0004-bank-connection.md).
/// </summary>
internal sealed class PaymentSignatures(
    IOptions<PasskeySettings> settings, UserManager<Customer> identity, CustomerStore store, CustomerDirectory customers, AccountsDbContext database,
    OneTimeNotes notes, CurrentCustomer me, CurrentSession session, SignInLog log)
{
    /// <summary>The first part of a challenge, which is new each time. The W3C wants 16 at least.</summary>
    private const int RandomBytes = 32;

    /// <summary>
    /// In letters. A phone sends about a thousand, and more with a long key. All that it signed is saved and goes to the bank, so nobody may send a book.
    /// </summary>
    private const int LongestAnswer = 8_000;

    /// <summary>As long as Identity gives people for everything else. The payment itself is over sooner than that.</summary>
    private const uint MillisecondsToAnswer = 300_000;

    /// <summary>Asks this phone to sign a payment with its own passkey. Answers null if Face ID is turned off for it.</summary>
    public async Task<JsonElement?> AskAsync(ApprovalSubject subject, CancellationToken cancellationToken)
    {
        var securityStamp = await customers.GetSecurityStampAsync(me.Id);
        UserPasskeyInfo? passkey;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            passkey = await FindOnThisPhoneAsync(cancellationToken);
        }

        if (passkey is null)
        {
            return null;
        }

        var salt = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        byte[] challenge = [.. RandomNumberGenerator.GetBytes(RandomBytes), .. HashOf(subject, salt)];
        await notes.KeepAsync(ChallengeFor(subject), JsonSerializer.Serialize(new Question(challenge, salt)), securityStamp);
        // This phone has the key itself. Without saying so, a browser could also offer to use another one.
        var key = new PublicKeyCredentialDescriptor(PublicKeyCredentialType.PublicKey, passkey.CredentialId, [AuthenticatorTransport.Internal]);
        return JsonElement.Parse(AssertionOptions.Create(Rules(), challenge, [key], UserVerificationRequirement.Required, extensions: null).ToJson());
    }

    /// <summary>
    /// Checks what the phone signed after <see cref="AskAsync"/>. Only the passkey of this phone counts, not every one of this person, and no longer
    /// than Face ID is on here.
    /// </summary>
    /// <returns>If it is right, also what shows it to the bank.</returns>
    public async Task<(PasskeyCheck Check, PasskeyProof? Proof)> CheckAsync(JsonElement answer, ApprovalSubject subject, CancellationToken cancellationToken)
    {
        // Gone before anybody looks at the signature, so no challenge gets two tries.
        if (await notes.TakeAsync(ChallengeFor(subject)) is not { } note)
        {
            return (PasskeyCheck.ChallengeOver, null);
        }

        // Made anew from what would be paid now. It is the same as when the phone was asked, or that challenge is of no use.
        var question = JsonSerializer.Deserialize<Question>(note.Text)!;
        if (!question.Challenge.AsSpan(RandomBytes).SequenceEqual(HashOf(subject, question.Salt)))
        {
            return (PasskeyCheck.ChallengeOver, null);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two at the same moment wait here for each other, so both can't start from the same counter.
        var customer = await customers.GetLockedAsync(me.Id, cancellationToken);
        if (session.PasskeyId is not { } id || await FindOnThisPhoneAsync(cancellationToken) is not { } passkey)
        {
            return (PasskeyCheck.ChallengeOver, null);
        }

        AuthenticatorAssertionRawResponse signed;
        try
        {
            signed = await VerifyAsync(answer, question.Challenge, passkey, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Nothing in there is ours, not even a question to the database. So whatever goes wrong comes from what somebody sent, and the log gets only
            // the name of the mistake: the words can repeat what was sent.
            log.WrongPasskey(me.Id, error is Fido2VerificationException { Code: var code } ? $"{code}" : error.GetType().Name);
            return (PasskeyCheck.Wrong, null);
        }

        CustomerDirectory.Ensure(await identity.AddOrUpdatePasskeyAsync(customer, passkey)); // its counter
        await transaction.CommitAsync(cancellationToken);
        return (PasskeyCheck.Right, new(id, new(
            Base64Url.EncodeToString(passkey.CredentialId), Base64Url.EncodeToString(passkey.PublicKey), Base64Url.EncodeToString(signed.Response.ClientDataJson),
            Base64Url.EncodeToString(signed.Response.AuthenticatorData), Base64Url.EncodeToString(signed.Response.Signature), question.Salt,
            PaymentTerms.TextOf(subject.Terms!.Until))));
    }

    /// <summary>
    /// The steps of the W3C (Web Authentication, 7.2). The library does all but two about which it can't know anything, and one in which it believes the sender.
    /// </summary>
    /// <param name="passkey">Gets the new counter.</param>
    private async Task<AuthenticatorAssertionRawResponse> VerifyAsync(JsonElement answer, byte[] challenge, UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        var signed = answer.GetRawText().Length <= LongestAnswer ? answer.Deserialize<AuthenticatorAssertionRawResponse>() : null;
        if (signed is null)
        {
            throw new JsonException("It is nothing, or too long.");
        }

        // On a developer's own computer our page can have any port, and the library wants to know which.
        var page = JsonElement.Parse(signed.Response.ClientDataJson).GetProperty("origin").GetString()!;
        if (!settings.Value.IsOurs(page))
        {
            throw new Fido2VerificationException("Another page asked for it.");
        }

        // The library looks at the domain too. But if the sender says that the key is of the kind from before this standard, it compares with nothing, and nobody
        // has signed that. Then the payer's bank would refuse what Payzo has accepted.
        var phone = AuthenticatorData.Parse(signed.Response.AuthenticatorData);
        if (!phone.RpIdHash.AsSpan().SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(settings.Value.Domain))))
        {
            throw new Fido2VerificationException("It is a key for another domain.");
        }

        // That never changes for a key. The library doesn't know how it was before.
        if (phone.IsBackupEligible != passkey.IsBackupEligible)
        {
            throw new Fido2VerificationException("It is another kind of key than before.");
        }

        var rules = Rules(page);
        var result = await new Fido2(rules).MakeAssertionAsync(
            new()
            {
                AssertionResponse = signed,
                OriginalOptions = AssertionOptions.Create(rules, challenge, [new(passkey.CredentialId)], UserVerificationRequirement.Required, extensions: null),
                StoredPublicKey = passkey.PublicKey,
                StoredSignatureCounter = passkey.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (said, _) => Task.FromResult(said.UserHandle.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes($"{me.Id}"))),
            },
            cancellationToken);
        (passkey.SignCount, passkey.IsBackedUp) = (result.SignCount, result.IsBackedUp);
        return signed;
    }

    private Fido2Configuration Rules(string? page = null) =>
        new() { RPID = settings.Value.Domain, RPName = "Payzo", Origins = new HashSet<string>(page is null ? [] : [page]), Timeout = MillisecondsToAnswer };

    private async Task<UserPasskeyInfo?> FindOnThisPhoneAsync(CancellationToken cancellationToken) =>
        session.PasskeyId is { } id ? await store.FindPasskeyAsync(id, me.Id, cancellationToken) : null;

    private static byte[] HashOf(ApprovalSubject subject, string salt) =>
        SHA256.HashData(Encoding.UTF8.GetBytes((subject.Terms ?? throw new ArgumentException($"{subject} is no payment.")).TextWith(salt)));

    /// <summary>One for each phone and each payment. A new one takes the place of the last.</summary>
    private string ChallengeFor(ApprovalSubject subject) => $"challenge/{session.Id}/{subject}";

    /// <summary>What has to be remembered until the phone answers. The salt never leaves the server before the bank gets it.</summary>
    private sealed record Question(byte[] Challenge, string Salt);
}
