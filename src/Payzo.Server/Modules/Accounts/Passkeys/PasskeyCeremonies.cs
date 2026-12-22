using System.Data.Common;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <summary>What the browser needs, as the W3C writes it down, with a challenge that works once.</summary>
internal sealed record PasskeyOptionsResponse(JsonElement Options);

internal enum PasskeyCheck
{
    Right,
    Wrong,

    /// <summary>The challenge was used already, or is too old. Nobody looked at the signature.</summary>
    ChallengeOver,
}

/// <summary>
/// Makes and uses passkeys. Identity's own <see cref="IPasskeyHandler{TUser}"/> writes the challenges and checks what the
/// phone signed. Around it, this keeps each challenge on the server. Identity's <c>SignInManager</c> keeps it in a cookie
/// and deletes that afterwards, but whoever copied the cookie could use the same challenge again.
/// </summary>
internal sealed class PasskeyCeremonies(
    IPasskeyHandler<Customer> passkeys, UserManager<Customer> identity, CustomerStore store, CustomerDirectory customers,
    AccountsDbContext database, OneTimeNotes notes, CurrentCustomer me, CurrentSession session, SignInLog log)
{
    private const string New = "new-passkey";
    private const string Existing = "existing-passkey";

    /// <summary>Asks this phone to use its passkey. Answers null if Face ID is turned off for it.</summary>
    /// <param name="subject">What the answer will be good for, and for nothing else.</param>
    public async Task<JsonElement?> AskAsync(ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
        session.HasPasskey ? await AskForAnyAsync($"{subject}", approval: null, context, cancellationToken) : null;

    /// <summary>
    /// Checks what the phone signed after <see cref="AskAsync"/>. If Face ID was turned off in between, that is over, also
    /// when the passkey itself still counts because another phone uses it.
    /// </summary>
    public async Task<PasskeyCheck> CheckAsync(
        JsonElement passkey, ApprovalSubject subject, HttpContext context, CancellationToken cancellationToken) =>
        session.HasPasskey ? await CheckAsync(passkey, $"{subject}", isNewHere: false, context, cancellationToken) : PasskeyCheck.ChallengeOver;

    /// <summary>
    /// Asks this phone to make a passkey. If the customer has some already, one of them can be on this phone, and then the
    /// browser refuses to make another. For that case there is also a question for the one that is there.
    /// </summary>
    public async Task<(JsonElement New, JsonElement? Existing)> AskForNewAsync(
        Approval approval, HttpContext context, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.AddPasskey);

        // The phone keeps this name and shows it to its owner, so it isn't the whole number.
        var name = (await customers.GetPhoneAsync(me.Id, cancellationToken)).Masked;
        PasskeyCreationOptionsResult asked;
        bool hasSome;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            asked = await passkeys.MakeCreationOptionsAsync(new() { Id = me.Id.ToString(), Name = name, DisplayName = name }, context);
            hasSome = await database.Passkeys.AnyAsync(cancellationToken);
        }

        await notes.KeepAsync(ChallengeFor(New), asked.AttestationState!, approval.SecurityStamp);
        return (JsonElement.Parse(asked.CreationOptionsJson), hasSome ? await AskForAnyAsync(Existing, approval, context, cancellationToken) : null);
    }

    /// <summary>Turns Face ID on for this phone, with the passkey it has just made.</summary>
    public async Task<PasskeyCheck> AddNewAsync(JsonElement passkey, HttpContext context, CancellationToken cancellationToken)
    {
        if (await notes.TakeAsync(ChallengeFor(New)) is not { } challenge)
        {
            return PasskeyCheck.ChallengeOver;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var customer = await customers.GetLockedAsync(me.Id, cancellationToken);
        var made = await passkeys.PerformAttestationAsync(new()
        {
            HttpContext = context,
            CredentialJson = passkey.GetRawText(),
            AttestationState = challenge.Text,
        });
        if (!made.Succeeded)
        {
            return Refuse(made.Failure);
        }

        // The state says whom the passkey is for. It comes from our own note, for this session. This makes sure all the same.
        if (made.UserEntity.Id != me.Id.ToString())
        {
            return PasskeyCheck.Wrong;
        }

        try
        {
            CustomerDirectory.Ensure(await identity.AddOrUpdatePasskeyAsync(customer, made.Passkey));
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            log.WrongPasskey(me.Id, "Another customer has it already.");
            return PasskeyCheck.Wrong;
        }

        await UseOnThisPhoneAsync(made.Passkey, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PasskeyCheck.Right;
    }

    /// <summary>Turns Face ID on for this phone, with one of the customer's passkeys that it has already.</summary>
    public Task<PasskeyCheck> AddExistingAsync(JsonElement passkey, HttpContext context, CancellationToken cancellationToken) =>
        CheckAsync(passkey, Existing, isNewHere: true, context, cancellationToken);

    /// <summary>Turns Face ID off for this phone.</summary>
    public async Task RemoveAsync(Approval approval, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalSubject.RemovePasskey);

        var id = session.Id;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await customers.GetLockedAsync(me.Id, cancellationToken); // another phone may start to use it at this moment
        await database.Sessions.Where(one => one.Id == id)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.PasskeyId, (Guid?)null), cancellationToken);
        await database.DeleteUnusedPasskeysAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <param name="approval">What allowed it, if it needs one.</param>
    private async Task<JsonElement> AskForAnyAsync(
        string purpose, Approval? approval, HttpContext context, CancellationToken cancellationToken)
    {
        var securityStamp = approval?.SecurityStamp ?? await customers.GetSecurityStampAsync(me.Id);
        PasskeyRequestOptionsResult asked;
        await using (await database.Database.BeginTransactionAsync(cancellationToken))
        {
            asked = await passkeys.MakeRequestOptionsAsync(await identity.FindByIdAsync(me.Id.ToString()), context);
        }

        await notes.KeepAsync(ChallengeFor(purpose), asked.AssertionState!, securityStamp);
        return JsonElement.Parse(asked.RequestOptionsJson);
    }

    private async Task<PasskeyCheck> CheckAsync(
        JsonElement passkey, string purpose, bool isNewHere, HttpContext context, CancellationToken cancellationToken)
    {
        // Gone before anybody looks at the signature, so no challenge gets two tries.
        if (await notes.TakeAsync(ChallengeFor(purpose)) is not { } challenge)
        {
            return PasskeyCheck.ChallengeOver;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Two at the same moment wait here for each other, so both can't start from the same counter.
        await customers.GetLockedAsync(me.Id, cancellationToken);
        var used = await passkeys.PerformAssertionAsync(new()
        {
            HttpContext = context,
            CredentialJson = passkey.GetRawText(),
            AssertionState = challenge.Text,
        });
        if (!used.Succeeded)
        {
            return Refuse(used.Failure);
        }

        // The state names the customer it was made for. It comes from our own note, for this session. This makes sure all the same.
        if (used.User.Id != me.Id)
        {
            return PasskeyCheck.Wrong;
        }

        CustomerDirectory.Ensure(await identity.AddOrUpdatePasskeyAsync(used.User, used.Passkey)); // its counter
        if (isNewHere)
        {
            await UseOnThisPhoneAsync(used.Passkey, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return PasskeyCheck.Right;
    }

    /// <summary>A passkey that this phone used before isn't needed any more, unless another phone uses it.</summary>
    private async Task UseOnThisPhoneAsync(UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        var (id, credentialHash) = (session.Id, store.HashOf(passkey.CredentialId));
        var passkeyId = await database.Passkeys.Where(row => row.CredentialHash == credentialHash)
            .Select(row => (Guid?)row.Id).SingleAsync(cancellationToken);
        await database.Sessions.Where(one => one.Id == id)
            .ExecuteUpdateAsync(one => one.SetProperty(it => it.PasskeyId, passkeyId), cancellationToken);
        await database.DeleteUnusedPasskeysAsync(cancellationToken);
    }

    /// <summary>
    /// Identity turns everything that goes wrong into "this passkey is wrong", also a database that doesn't answer. That one
    /// is our fault and not the person's.
    /// </summary>
    private PasskeyCheck Refuse(PasskeyException failure)
    {
        for (var cause = failure.InnerException; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException)
            {
                throw failure;
            }
        }

        // Some of these reasons repeat what the phone sent. It must not be able to write lines of its own into the log.
        log.WrongPasskey(me.Id, new([.. failure.Message.Take(200).Select(letter => char.IsControl(letter) ? ' ' : letter)]));
        return PasskeyCheck.Wrong;
    }

    /// <summary>One for each phone and each purpose. A new one takes the place of the last.</summary>
    private string ChallengeFor(string purpose) => $"challenge/{session.Id}/{purpose}";
}
