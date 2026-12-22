using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Customers;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>One phone or browser on which a customer is signed in. Signing out deletes it.</summary>
internal sealed class Session
{
    public required Guid Id { get; init; }

    public required Guid CustomerId { get; init; }

    public required DateTimeOffset SignedInAt { get; init; }

    public required DateTimeOffset LastUsedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<Session>
    {
        public void Configure(EntityTypeBuilder<Session> builder)
        {
            builder.Property(session => session.Id).ValueGeneratedNever();
            builder.HasOne<Customer>().WithMany().HasForeignKey(session => session.CustomerId);
        }
    }
}

/// <summary>One of the longer-lived tokens of a session, which are replaced on every use.</summary>
internal sealed class SessionToken
{
    /// <summary>The hash of the token. The token itself is 256 random bits, so this needs no key.</summary>
    public required byte[] Hash { get; init; }

    public required Guid SessionId { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>How many tokens came before it.</summary>
    public required int Generation { get; init; }

    /// <summary>When a newer token was used. After that, only a thief still has this one.</summary>
    public DateTimeOffset? RetiredAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<SessionToken>
    {
        public void Configure(EntityTypeBuilder<SessionToken> builder)
        {
            builder.HasKey(token => token.Hash);
            // With the customer, so a token can't belong to somebody else's session.
            builder.HasOne<Session>().WithMany()
                .HasForeignKey(token => new { token.SessionId, token.CustomerId })
                .HasPrincipalKey(session => new { session.Id, session.CustomerId });
        }
    }
}
