using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>How somebody hears of something.</summary>
internal enum Channel
{
    /// <summary>On all their phones that get notifications.</summary>
    Phone,

    Email,
}

/// <summary>
/// Says that a person was told about one step of a payment, or about a part that went back, or that there was nowhere to tell them. The same event can come again and again,
/// also days later: whoever finds this makes no new messages. Phones and emails have one each, so that neither waits for the other.
/// </summary>
internal sealed class Notice
{
    /// <summary>In the place of a payment's step, for the code that somebody needs to confirm their email address.</summary>
    public const string EmailCode = "email-code";

    /// <summary>In the place of a payment's step, for a part of a completed payment that went back.</summary>
    public const string MoneyBack = "money-back";

    public required Guid Id { get; init; }

    /// <summary>Who is told.</summary>
    public required Guid CustomerId { get; init; }

    /// <summary>The payment, the part of it that went back, or the code.</summary>
    public required Guid AboutId { get; init; }

    /// <summary>The step of the payment, <see cref="MoneyBack"/> or <see cref="EmailCode"/>.</summary>
    public required string Step { get; init; }

    public required Channel Channel { get; init; }

    public required DateTimeOffset MadeAt { get; init; }

    /// <summary>An event can come again for as long as it is kept, and never after that (<c>EventsSettings.KeepFor</c>).</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(60);

    internal sealed class Configuration : IEntityTypeConfiguration<Notice>
    {
        public void Configure(EntityTypeBuilder<Notice> builder)
        {
            builder.ToTable("notices", table => table.HasCheckConstraint("ck_notices_channel", $"channel in ('{nameof(Channel.Phone)}', '{nameof(Channel.Email)}')"));
            builder.Property(notice => notice.Id).ValueGeneratedNever();
            builder.Property(notice => notice.Channel).HasConversion<string>();
            builder.HasIndex(notice => new { notice.CustomerId, notice.AboutId, notice.Step, notice.Channel }).IsUnique();
        }
    }
}

/// <summary>One notification for one phone, or one email. It holds no words and no address: these are looked up when it goes out.</summary>
internal sealed class Message
{
    public required Guid Id { get; init; }

    public required Guid NoticeId { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>Where it goes. Null for an email, of which there is only one.</summary>
    public required Guid? PhoneId { get; init; }

    public Channel Channel => PhoneId is null ? Channel.Email : Channel.Phone;

    public int Tries { get; init; }

    /// <summary>Until then nobody sends it, because somebody is doing that just now, or because it went wrong a moment ago.</summary>
    public required DateTimeOffset NotBefore { get; init; }

    /// <summary>When Google, Apple or whoever sends our emails took it. Nobody knows whether the person has read it.</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary>When it turned out that nobody should get it any more, for example because the person has signed out there.</summary>
    public DateTimeOffset? DroppedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Message>
    {
        public void Configure(EntityTypeBuilder<Message> builder)
        {
            builder.ToTable("messages");
            builder.Property(message => message.Id).ValueGeneratedNever();
            builder.Ignore(message => message.Channel);
            builder.HasOne<Notice>().WithMany().HasForeignKey(message => message.NoticeId).OnDelete(DeleteBehavior.Cascade);
            builder.HasIndex(message => message.NoticeId);
            builder.HasIndex(message => message.CustomerId);
        }
    }
}
