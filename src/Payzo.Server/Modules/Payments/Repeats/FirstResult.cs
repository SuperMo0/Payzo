using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Payments.Repeats;

/// <summary>What came of a request that did something, for when the same one comes again.</summary>
internal sealed class FirstResult
{
    public required Guid CustomerId { get; init; }

    /// <summary>What the app chose for this one thing that the person does.</summary>
    public required Guid Key { get; init; }

    /// <summary>A keyed hash of what was asked. A hash without a key would give a phone number away.</summary>
    public required string Fingerprint { get; init; }

    public required int Status { get; init; }

    /// <summary>The answer, as JSON, encrypted because it has a name in it.</summary>
    public required EncryptedText Body { get; init; }

    public required DateTimeOffset At { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<FirstResult>
    {
        public void Configure(EntityTypeBuilder<FirstResult> builder)
        {
            builder.ToTable("first_results");
            builder.HasKey(result => new { result.CustomerId, result.Key });
            builder.Property(result => result.Body).HasConversion(EncryptedText.Column);
        }
    }
}
