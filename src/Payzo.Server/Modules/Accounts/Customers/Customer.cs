using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Customers;

/// <summary>
/// A person with a Payzo account, kept by ASP.NET Core Identity. Its user name is the keyed hash of the phone number:
/// it finds a customer, and says nothing about the number. Its password is the PIN.
/// </summary>
internal sealed class Customer : IdentityUser<Guid>
{
    public required EncryptedText Phone { get; init; }

    /// <summary>Only for the version of the server before this one: see <see cref="Contracts.ICustomerProfile.SetNameFromBankAsync"/>.</summary>
    public EncryptedText? Name { get; init; }

    /// <summary>When the person said that they are 18 or older.</summary>
    public required DateTimeOffset AdultConfirmedAt { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Since when nobody can pay with this account, because of five wrong PINs. A new PIN ends it, and nothing else.</summary>
    public DateTimeOffset? PaymentsLockedAt { get; set; }

    /// <summary>How many wrong PINs in a row were typed while signing in, on whichever phone.</summary>
    public int SignInWrongPins { get; init; }

    /// <summary>Until then, nobody can sign in. Phones that are signed in go on.</summary>
    public DateTimeOffset? SignInPinPausedUntil { get; init; }

    /// <summary>
    /// When signing in had used up its tries, if ever (<see cref="CustomerDirectory.CheckPinAsync"/>). From then on, wrong ones that are typed there pause only
    /// signing in. So nobody who gets the codes of this number can lock the owner's payments again and again. It stays for
    /// good, also after a new PIN, and takes nothing away from the owner.
    /// </summary>
    public DateTimeOffset? SignInPinsUsedUpAt { get; init; }

    /// <summary>A hash has only one way to be written.</summary>
    public override string? NormalizedUserName { get => UserName; set { } }

    /// <summary>For everybody, wrong PINs count.</summary>
    public override bool LockoutEnabled { get => true; set { } }

    /// <summary>Where these values belong, for <see cref="PersonalDataEncryption"/>.</summary>
    public static string PhonePlace(Guid id) => $"accounts.customers.phone/{id}";

    public static string NamePlace(Guid id) => $"accounts.customers.name/{id}";

    public static string PinHashPlace(Guid id) => $"accounts.customers.pin_hash/{id}";

    internal sealed class Configuration : IEntityTypeConfiguration<Customer>
    {
        public void Configure(EntityTypeBuilder<Customer> builder)
        {
            // Chosen before the row exists, because the encrypted values are bound to it.
            builder.Property(customer => customer.Id).ValueGeneratedNever();
            builder.Property(customer => customer.UserName).HasColumnName("phone_lookup").IsRequired();
            builder.HasIndex(customer => customer.UserName).IsUnique();
            builder.Property(customer => customer.Phone).HasConversion(EncryptedText.Column);
            builder.Property(customer => customer.Name).HasConversion(EncryptedText.Column);
            builder.Property(customer => customer.PasswordHash).HasColumnName("pin_hash").IsRequired();
            builder.Property(customer => customer.SecurityStamp).IsRequired();
            builder.Property(customer => customer.ConcurrencyStamp).IsRequired().IsConcurrencyToken();
            builder.Property(customer => customer.AccessFailedCount).HasColumnName("wrong_pins");
            builder.Property(customer => customer.LockoutEnd).HasColumnName("pin_paused_until");
            builder.Property(customer => customer.SignInWrongPins).HasDefaultValue(0);

            // Identity can do more than we use.
            builder.Ignore(customer => customer.NormalizedUserName);
            builder.Ignore(customer => customer.LockoutEnabled);
            builder.Ignore(customer => customer.Email);
            builder.Ignore(customer => customer.NormalizedEmail);
            builder.Ignore(customer => customer.EmailConfirmed);
            builder.Ignore(customer => customer.PhoneNumber);
            builder.Ignore(customer => customer.PhoneNumberConfirmed);
            builder.Ignore(customer => customer.TwoFactorEnabled);

            // Identity writes the whole row whenever a PIN was wrong, and the server may change only these columns.
            string[] changing = [nameof(PasswordHash), nameof(SecurityStamp), nameof(AccessFailedCount), nameof(LockoutEnd), nameof(PaymentsLockedAt), nameof(ConcurrencyStamp)];
            foreach (var property in builder.Metadata.GetProperties().Where(property => !property.IsKey() && !changing.Contains(property.Name)))
            {
                property.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
            }
        }
    }
}
