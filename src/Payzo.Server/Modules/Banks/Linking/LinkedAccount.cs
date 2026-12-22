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

    /// <summary>What the bank's connection needs to use the account, such as a token.</summary>
    public required EncryptedText Access { get; init; }

    public required DateTimeOffset LinkedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<LinkedAccount>
    {
        public void Configure(EntityTypeBuilder<LinkedAccount> builder)
        {
            builder.Property(account => account.Id).ValueGeneratedNever();
            builder.Property(account => account.AccountNumber).HasConversion(EncryptedText.Column);
            builder.Property(account => account.Access).HasConversion(EncryptedText.Column);
            builder.HasIndex(account => new { account.CustomerId, account.AccountLookup }).IsUnique();
        }
    }
}

/// <summary>
/// Says which customer a person at a bank is. One person can have only one Payzo account, and this row holds it, also
/// for their second account at the same bank.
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
