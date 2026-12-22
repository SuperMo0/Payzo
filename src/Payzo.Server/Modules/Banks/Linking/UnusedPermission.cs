using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// A permission that Payzo has at a bank and doesn't use any more, until the bank has heard that. It says nothing about
/// whose it was, because nobody needs to know.
/// </summary>
internal sealed class UnusedPermission
{
    public required Guid Id { get; init; }

    /// <summary>Which bank, by the id in the settings.</summary>
    public required string Bank { get; init; }

    /// <summary>What the bank's connection needs to give it back.</summary>
    public required EncryptedText Access { get; init; }

    public required DateTimeOffset UnusedSince { get; init; }

    /// <summary>When the bank is told the next time.</summary>
    public required DateTimeOffset TryAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<UnusedPermission>
    {
        public void Configure(EntityTypeBuilder<UnusedPermission> builder)
        {
            builder.Property(permission => permission.Id).ValueGeneratedNever();
            builder.Property(permission => permission.Access).HasConversion(EncryptedText.Column);
            builder.HasIndex(permission => permission.TryAt);
        }
    }
}
