using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>A person with a Payzo account.</summary>
internal sealed class Customer
{
    /// <summary>Chosen before the row exists, because the encrypted values are bound to it.</summary>
    public required Guid Id { get; init; }

    /// <summary>The keyed hash of the phone number: finds a customer, and says nothing about the number.</summary>
    public required byte[] PhoneLookup { get; init; }

    public required EncryptedText Phone { get; init; }

    /// <summary>Comes from the customer's bank when they link an account, so it is empty until then.</summary>
    public EncryptedText? Name { get; init; }

    public required EncryptedText PinHash { get; init; }

    /// <summary>How many tries at the PIN there were since the last right one.</summary>
    public int PinTries { get; private set; }

    public DateTimeOffset? LastPinTryAt { get; private set; }

    /// <summary>When the person said that they are 18 or older.</summary>
    public required DateTimeOffset AdultConfirmedAt { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Counts a try at the PIN. After five that were wrong, the next must wait for 15 minutes, and after each
    /// further one twice as long, up to a day. Only somebody who holds the phone gets this far, so a stranger
    /// can't make its owner wait.
    /// </summary>
    /// <returns>How long to wait, if this try doesn't count yet.</returns>
    public TimeSpan? TakePinTry(DateTimeOffset now)
    {
        const int freeTries = 5;
        var pause = PinTries < freeTries
            ? TimeSpan.Zero
            : TimeSpan.FromMinutes(Math.Min(15 * Math.Pow(2, PinTries - freeTries), 24 * 60));
        if (LastPinTryAt + pause - now is { Ticks: > 0 } wait)
        {
            return wait;
        }

        PinTries++;
        LastPinTryAt = now;
        return null;
    }

    public void PinWasRight() => (PinTries, LastPinTryAt) = (0, null);

    /// <summary>Where these values belong, for <see cref="Encryption"/>.</summary>
    public static string PhonePlace(Guid id) => $"accounts.customers.phone/{id}";

    public static string NamePlace(Guid id) => $"accounts.customers.name/{id}";

    public static string PinHashPlace(Guid id) => $"accounts.customers.pin_hash/{id}";

    internal sealed class Configuration : IEntityTypeConfiguration<Customer>
    {
        public void Configure(EntityTypeBuilder<Customer> builder)
        {
            builder.Property(customer => customer.Id).ValueGeneratedNever();
            builder.HasIndex(customer => customer.PhoneLookup).IsUnique();
            builder.Property(customer => customer.Phone).HasConversion(EncryptedText.Column);
            builder.Property(customer => customer.Name).HasConversion(EncryptedText.Column);
            builder.Property(customer => customer.PinHash).HasConversion(EncryptedText.Column);
        }
    }
}
