using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Banks.Linking;

/// <summary>
/// A permission that Payzo has at a bank and doesn't use, until the bank has heard that. It says nothing about whose it was,
/// because nobody needs to know. The log has the moment in which somebody removed an account, so this has only the day.
/// </summary>
internal sealed class UnusedPermission
{
    /// <summary>A random one. A UUID of version 7 would have the moment in it.</summary>
    public required Guid Id { get; init; }

    /// <summary>Which bank, by the id in the settings.</summary>
    public required string Bank { get; init; }

    /// <summary>What the bank's connection needs to give it back.</summary>
    public required EncryptedText Access { get; init; }

    public required DateOnly UnusedSince { get; init; }

    /// <summary>How often the bank was told later, after the first time. It stops counting where the wait stops growing.</summary>
    public required short Tries { get; init; }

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
