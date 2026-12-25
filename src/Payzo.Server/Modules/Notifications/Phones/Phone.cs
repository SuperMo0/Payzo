using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Notifications.Phones;

/// <summary>A phone that gets notifications. It counts only as long as its owner is signed in there.</summary>
internal sealed class Phone
{
    /// <summary>The one from Accounts (<c>ICurrentPhone.Id</c>), so each phone is in here once.</summary>
    public required Guid Id { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>A keyed hash of the address where its browser gets notifications. <see cref="PhoneAddress"/> says who has that address now.</summary>
    public required string AddressHash { get; init; }

    /// <summary>
    /// The address and the two keys of the browser (<see cref="Subscription"/>). Whoever knows them could send this phone something in our
    /// name if they had our key too, and could recognise the phone elsewhere.
    /// </summary>
    public required EncryptedText Subscription { get; init; }

    /// <summary>The public half of our key that the browser was given (<see cref="Keys.Push"/>). It takes notifications with no other.</summary>
    public required string MadeFor { get; init; }

    public required DateTimeOffset AddedAt { get; init; }

    /// <summary>Where the subscription belongs, for <see cref="PersonalDataEncryption"/>.</summary>
    public static string SubscriptionPlace(Guid id, Guid customer) => $"notifications.phones.subscription/{id}/{customer}";

    internal sealed class Configuration : IEntityTypeConfiguration<Phone>
    {
        public void Configure(EntityTypeBuilder<Phone> builder)
        {
            builder.ToTable("phones");
            builder.Property(phone => phone.Id).ValueGeneratedNever();
            builder.Property(phone => phone.Subscription).HasConversion(EncryptedText.Column);
            builder.HasIndex(phone => phone.CustomerId);
        }
    }
}

/// <summary>
/// Which phone has an address now. Two people can use the same browser one after the other, and then it is the same address: it
/// belongs to whoever switched notifications on last. Nobody can see the other one's row in <see cref="Phone"/>, so this has a table
/// of its own, which says nothing about whose phone it is.
/// </summary>
internal sealed class PhoneAddress
{
    public required string AddressHash { get; init; }

    public required Guid PhoneId { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<PhoneAddress>
    {
        public void Configure(EntityTypeBuilder<PhoneAddress> builder)
        {
            builder.ToTable("phone_addresses");
            builder.HasKey(address => address.AddressHash);
            builder.HasIndex(address => address.PhoneId);
        }
    }
}
