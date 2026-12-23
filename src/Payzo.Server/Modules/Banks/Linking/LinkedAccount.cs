using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>A bank account that a customer has connected.</summary>
internal sealed class LinkedAccount
{
    public required Guid Id { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>Which bank, by the id in the settings.</summary>
    public required string Bank { get; init; }

    /// <summary>The keyed hash of the bank and the account number. It finds an account again, and says nothing about it.</summary>
    public required string AccountLookup { get; init; }

    public required EncryptedText AccountNumber { get; init; }

    /// <summary>
    /// The full name of the owner, as this bank has it: the one that somebody sees who pays into this account. Null only if the
    /// version of the server before this one linked it. Such an account can't be used until its owner links it again.
    /// </summary>
    public required EncryptedText? Name { get; init; }

    /// <summary>What the bank's connection needs to use the account, such as a token.</summary>
    public required EncryptedText Access { get; init; }

    public required DateTimeOffset LinkedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<LinkedAccount>
    {
        public void Configure(EntityTypeBuilder<LinkedAccount> builder)
        {
            builder.Property(account => account.Id).ValueGeneratedNever();
            builder.Property(account => account.AccountNumber).HasConversion(EncryptedText.Column);
            builder.Property(account => account.Name).HasConversion(EncryptedText.Column);
            builder.Property(account => account.Access).HasConversion(EncryptedText.Column);
            builder.HasIndex(account => new { account.CustomerId, account.AccountLookup }).IsUnique();
        }
    }
}

/// <summary>
/// Says in which of their linked accounts a customer receives money. Whoever has a linked account has exactly one such
/// row: the key of this table allows no second, and foreign keys in both directions allow neither none nor an account that
/// isn't there or isn't theirs. The first account that somebody links gets the row by a trigger. The migration
/// <c>AddReceivingAccounts</c> has all of that.
/// </summary>
internal sealed class ReceivingAccount
{
    public required Guid CustomerId { get; init; }

    public required Guid AccountId { get; init; }

    /// <summary>
    /// Whether the customer has chosen this account, or it is the first that they linked. False if it only has the place because the
    /// database wants one there, after they removed the one that they had chosen and none of the others could get money. Then money arrives
    /// nowhere until they choose.
    /// </summary>
    public required bool IsChosen { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<ReceivingAccount>
    {
        public void Configure(EntityTypeBuilder<ReceivingAccount> builder)
        {
            builder.HasKey(receiving => receiving.CustomerId);
            // For the row that the database adds with the first account, and for the version of the server before this one.
            builder.Property(receiving => receiving.IsChosen).HasDefaultValue(true);
        }
    }
}

/// <summary>
/// Says which customer a person at a bank is. One person can have only one Payzo account, and this row holds it, also
/// for their second account at the same bank. It stays after they have removed all of them. So nobody else at the bank can take
/// their place, and a phone code alone never gives them a new PIN (#43): only whoever has no such row has never linked a bank.
/// </summary>
internal sealed class BankCustomer
{
    /// <summary>The keyed hash of the bank and its reference for the person.</summary>
    public required string PersonLookup { get; init; }

    public required Guid CustomerId { get; init; }

    public required string Bank { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<BankCustomer>
    {
        public void Configure(EntityTypeBuilder<BankCustomer> builder)
        {
            builder.HasKey(person => person.PersonLookup);
            // And one Payzo account belongs to only one person of a bank.
            builder.HasIndex(person => new { person.CustomerId, person.Bank }).IsUnique();
        }
    }
}
