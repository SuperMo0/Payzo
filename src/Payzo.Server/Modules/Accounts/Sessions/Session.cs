using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>One phone or browser on which a customer is signed in. Signing out deletes it.</summary>
internal sealed class Session
{
    public required Guid Id { get; init; }

    /// <summary>The hash of what the phone's cookie holds. That is 256 random bits, so this needs no key.</summary>
    public required string KeyHash { get; init; }

    /// <summary>
    /// Who is signed in and since when, encrypted for exactly this row and key. This decides. The columns below only help
    /// to find rows, because whoever can write to the database can change them.
    /// </summary>
    public required string Ticket { get; init; }

    public required Guid CustomerId { get; init; }

    public required DateTimeOffset SignedInAt { get; init; }

    /// <summary>When the app last asked for something, correct to the hour (<see cref="SessionStore"/>).</summary>
    public required DateTimeOffset LastUsedAt { get; init; }

    /// <summary>
    /// When a person last did something in the app, encrypted for exactly this row and key. It decides whether the phone is
    /// locked (<see cref="SessionLock"/>), and without it the phone is.
    /// </summary>
    public EncryptedText? ActiveAt { get; init; }

    /// <summary>
    /// The passkey that this phone uses, while Face ID is turned on for it. It only says what to offer there. Whether a
    /// passkey is good, its own row decides.
    /// </summary>
    public Guid? PasskeyId { get; init; }

    /// <summary>How many wrong PINs in a row were typed on this phone.</summary>
    public int WrongPins { get; init; }

    /// <summary>
    /// How many were typed here since <see cref="WrongPinsSince"/>, also with right ones in between. With a copy of the cookie, the
    /// right ones can be the owner's, and the wrong ones somebody else's.
    /// </summary>
    public int WrongPinsLately { get; init; }

    /// <summary>When the first of these was typed. Two weeks later, a new count begins.</summary>
    public DateTimeOffset? WrongPinsSince { get; init; }

    /// <summary>Until then, no PIN counts on this phone.</summary>
    public DateTimeOffset? PinPausedUntil { get; init; }

    /// <summary>
    /// When this phone had used up its tries, if ever (<see cref="Customers.CustomerDirectory.CheckPinAsync"/>). From then on, wrong
    /// ones that are typed here pause only this phone. So nobody who holds it, or a copy of its cookie, can lock the owner's
    /// payments again and again.
    /// </summary>
    public DateTimeOffset? PinsUsedUpAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Session>
    {
        public void Configure(EntityTypeBuilder<Session> builder)
        {
            builder.Property(session => session.Id).ValueGeneratedNever();
            builder.HasIndex(session => session.KeyHash).IsUnique();
            builder.HasOne<Customer>().WithMany().HasForeignKey(session => session.CustomerId);
            builder.Property(session => session.WrongPins).HasDefaultValue(0);
            builder.Property(session => session.WrongPinsLately).HasDefaultValue(0);
            builder.Property(session => session.ActiveAt).HasConversion(EncryptedText.Column);
            builder.HasOne<Passkey>().WithMany().HasForeignKey(session => session.PasskeyId).OnDelete(DeleteBehavior.SetNull);
        }
    }
}
