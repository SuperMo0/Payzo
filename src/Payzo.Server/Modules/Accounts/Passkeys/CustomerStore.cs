using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Passkeys;

/// <summary>
/// Where Identity keeps customers. Its own store would write passkeys in plain text, and believe any row it finds. This
/// one encrypts each for its row and its customer, and passes over what it can't read.
/// </summary>
internal sealed class CustomerStore(
    AccountsDbContext database, PersonalDataEncryption encryption, KeyedHash hash, SignInLog log, IdentityErrorDescriber? describer = null)
    : UserOnlyStore<Customer, AccountsDbContext, Guid>(database, describer)
{
    public override async Task AddOrUpdatePasskeyAsync(Customer user, UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        var (row, _) = await FindAsync(user.Id, passkey.CredentialId, cancellationToken);
        if (row is null)
        {
            row = new() { Id = Guid.CreateVersion7(), CustomerId = user.Id, CredentialHash = HashOf(passkey.CredentialId), Data = default };
            Context.Passkeys.Add(row);
        }

        row.Data = encryption.Encrypt(JsonSerializer.Serialize(Contents.Of(passkey)), row.DataPlace);
        await SaveChanges(cancellationToken);
    }

    public override async Task<IList<UserPasskeyInfo>> GetPasskeysAsync(Customer user, CancellationToken cancellationToken)
    {
        var rows = await Context.Passkeys.Where(passkey => passkey.CustomerId == user.Id).ToListAsync(cancellationToken);
        return [.. rows.Select(Read).OfType<UserPasskeyInfo>()];
    }

    /// <summary>
    /// Finds only the current customer's, because the database shows no others. The index of the table refuses a key that
    /// somebody else has already.
    /// </summary>
    public override async Task<Customer?> FindByPasskeyIdAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        var credentialHash = HashOf(credentialId);
        var row = await Context.Passkeys.SingleOrDefaultAsync(passkey => passkey.CredentialHash == credentialHash, cancellationToken);
        return row is null ? null : await FindUserAsync(row.CustomerId, cancellationToken);
    }

    public override async Task<UserPasskeyInfo?> FindPasskeyAsync(Customer user, byte[] credentialId, CancellationToken cancellationToken) =>
        (await FindAsync(user.Id, credentialId, cancellationToken)).Passkey;

    /// <summary>Finds a passkey by our own id of it.</summary>
    /// <returns>Null if this customer has none with this id any more, or if somebody has changed it.</returns>
    public async Task<UserPasskeyInfo?> FindPasskeyAsync(Guid id, Guid customer, CancellationToken cancellationToken) =>
        await Context.Passkeys.AsNoTracking().SingleOrDefaultAsync(passkey => passkey.Id == id && passkey.CustomerId == customer, cancellationToken) is { } row
            ? Read(row) : null;

    public override async Task RemovePasskeyAsync(Customer user, byte[] credentialId, CancellationToken cancellationToken)
    {
        if ((await FindAsync(user.Id, credentialId, cancellationToken)).Row is { } row)
        {
            Context.Passkeys.Remove(row);
            await SaveChanges(cancellationToken);
        }
    }

    public string HashOf(byte[] credentialId) => hash.Of("passkey", Base64Url.EncodeToString(credentialId));

    private async Task<(Passkey? Row, UserPasskeyInfo? Passkey)> FindAsync(Guid customer, byte[] credentialId, CancellationToken cancellationToken)
    {
        var credentialHash = HashOf(credentialId);
        var row = await Context.Passkeys.SingleOrDefaultAsync(
            passkey => passkey.CustomerId == customer && passkey.CredentialHash == credentialHash, cancellationToken);
        // The hash only finds the row. Whose key it is stands in the encrypted part.
        return row is not null && Read(row) is { } passkey && passkey.CredentialId.AsSpan().SequenceEqual(credentialId) ? (row, passkey) : default;
    }

    private UserPasskeyInfo? Read(Passkey row)
    {
        try
        {
            return JsonSerializer.Deserialize<Contents>(encryption.Decrypt(row.Data, row.DataPlace))!.ToPasskey();
        }
        catch (CryptographicException)
        {
            log.ForeignPasskey(row.Id);
            return null;
        }
    }

    /// <summary>
    /// What checking a signature takes (W3C, "credential record"). What the phone sent when it made the key isn't kept,
    /// because nothing here would look at it again.
    /// </summary>
    private sealed record Contents(
        byte[] CredentialId, byte[] PublicKey, DateTimeOffset CreatedAt, uint SignCount, string[]? Transports,
        bool IsUserVerified, bool IsBackupEligible, bool IsBackedUp)
    {
        public static Contents Of(UserPasskeyInfo passkey) => new(
            passkey.CredentialId, passkey.PublicKey, passkey.CreatedAt, passkey.SignCount, passkey.Transports,
            passkey.IsUserVerified, passkey.IsBackupEligible, passkey.IsBackedUp);

        public UserPasskeyInfo ToPasskey() => new(
            CredentialId, PublicKey, CreatedAt, SignCount, Transports,
            IsUserVerified, IsBackupEligible, IsBackedUp, attestationObject: [], clientDataJson: []);
    }
}
