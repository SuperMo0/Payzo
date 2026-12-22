using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>One phone or browser on which a customer is signed in. Signing out deletes it.</summary>
internal sealed class Session
{
    public required Guid Id { get; init; }

    /// <summary>The hash of what the phone's cookie holds. That is 256 random bits, so this needs no key.</summary>
    public required string KeyHash { get; init; }

    public required Guid CustomerId { get; init; }

    public required DateTimeOffset SignedInAt { get; init; }

    /// <summary>Correct to the hour (<see cref="SessionStore"/>).</summary>
    public required DateTimeOffset LastUsedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Session>
    {
        public void Configure(EntityTypeBuilder<Session> builder)
        {
            builder.Property(session => session.Id).ValueGeneratedNever();
            builder.HasIndex(session => session.KeyHash).IsUnique();
            builder.HasOne<Customer>().WithMany().HasForeignKey(session => session.CustomerId);
        }
    }
}
