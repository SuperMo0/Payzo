using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Banks.Keys;

/// <summary>A public key that a bank has shown, so that each goes into the audit log once. Rows are only ever added.</summary>
internal sealed class SeenKey
{
    /// <summary>The id of the connection in the settings.</summary>
    public required string Connection { get; init; }

    /// <summary>Its fingerprint (RFC 7638), worked out by us: what the bank itself calls the key can be anything.</summary>
    public required string Fingerprint { get; init; }

    public required DateTimeOffset SeenAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<SeenKey>
    {
        public void Configure(EntityTypeBuilder<SeenKey> builder)
        {
            builder.ToTable("seen_keys");
            builder.HasKey(key => new { key.Connection, key.Fingerprint });
        }
    }
}
