using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Notifications.Emails;

/// <summary>Where a customer gets their receipts. They have shown that they read there. Whoever has no such row gets no emails.</summary>
internal sealed class Email
{
    public required Guid CustomerId { get; init; }

    /// <summary>Encrypted for this customer, so nobody can put it into somebody else's row, or see that two people have the same one.</summary>
    public required EncryptedText Address { get; init; }

    public bool GetsReceipts { get; init; } = true;

    public required DateTimeOffset ConfirmedAt { get; init; }

    /// <summary>When the provider said that there is no such mailbox. From then on nothing goes there, until somebody confirms it again.</summary>
    public DateTimeOffset? RefusedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Email>
    {
        public void Configure(EntityTypeBuilder<Email> builder)
        {
            builder.ToTable("emails");
            builder.HasKey(email => email.CustomerId);
            builder.Property(email => email.CustomerId).ValueGeneratedNever();
            builder.Property(email => email.Address).HasConversion(EncryptedText.Column);
            builder.Property(email => email.GetsReceipts).HasDefaultValue(true);
        }
    }
}

/// <summary>What became of the code that somebody wants.</summary>
internal enum CodeState
{
    /// <summary>The worker hasn't sent it yet.</summary>
    Waiting,

    /// <summary>The provider took it.</summary>
    Sent,

    /// <summary>It can't be sent, and isn't tried any more.</summary>
    Failed,

    /// <summary>There is no such mailbox.</summary>
    Refused,
}

/// <summary>
/// An address that nobody has confirmed yet. Nothing goes there but the code. A person has one at most: another one takes its place. It
/// is deleted a day after the last code was asked for (<see cref="ForgetNewEmails"/>).
/// </summary>
internal sealed class NewEmail
{
    /// <summary>For one code.</summary>
    public const int MostTries = 5;

    /// <summary>From when it is sent. And after so long nobody waits any more for one that couldn't be sent.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    public required Guid CustomerId { get; init; }

    public required EncryptedText Address { get; init; }

    /// <summary>Which code counts. Each time somebody asks for one, it gets a new id, and those before it are worth nothing.</summary>
    public required Guid CodeId { get; init; }

    public required DateTimeOffset AskedAt { get; init; }

    public required CodeState State { get; init; }

    /// <summary>The code, as a keyed hash. The worker writes it right before it sends the code, and nobody keeps the code itself.</summary>
    public string? CodeHash { get; init; }

    public DateTimeOffset? CodeEndsAt { get; init; }

    /// <summary>How often somebody has typed a code. Each one is counted before anybody looks at it.</summary>
    public int Tries { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<NewEmail>
    {
        public void Configure(EntityTypeBuilder<NewEmail> builder)
        {
            builder.ToTable("new_emails", table => table.HasCheckConstraint("ck_new_emails_state", "state in ('waiting', 'sent', 'failed', 'refused')"));
            builder.HasKey(email => email.CustomerId);
            builder.Property(email => email.CustomerId).ValueGeneratedNever();
            builder.Property(email => email.Address).HasConversion(EncryptedText.Column);
#pragma warning disable CA1308 // the words of the table are in small letters
            builder.Property(email => email.State).HasConversion(state => state.ToString().ToLowerInvariant(), text => Enum.Parse<CodeState>(text, ignoreCase: true));
#pragma warning restore CA1308
            builder.Property(email => email.Tries).HasDefaultValue(0);
        }
    }
}
