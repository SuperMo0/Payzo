using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>
/// Says that a person was told about one step of a payment, or that there was nobody to tell because no phone of theirs gets
/// notifications. The same event can come again and again, also days later: whoever finds this makes no new messages.
/// </summary>
internal sealed class Notice
{
    public required Guid Id { get; init; }

    /// <summary>Who is told.</summary>
    public required Guid CustomerId { get; init; }

    public required Guid PaymentId { get; init; }

    public required string Step { get; init; }

    public required DateTimeOffset MadeAt { get; init; }

    /// <summary>An event can come again for as long as it is kept, and never after that (<c>EventsSettings.KeepFor</c>).</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(60);

    internal sealed class Configuration : IEntityTypeConfiguration<Notice>
    {
        public void Configure(EntityTypeBuilder<Notice> builder)
        {
            builder.ToTable("notices");
            builder.Property(notice => notice.Id).ValueGeneratedNever();
            builder.HasIndex(notice => new { notice.CustomerId, notice.PaymentId, notice.Step }).IsUnique();
        }
    }
}

/// <summary>One notification for one phone. It holds no words: they are made when it goes out.</summary>
internal sealed class Message
{
    public required Guid Id { get; init; }

    public required Guid NoticeId { get; init; }

    public required Guid CustomerId { get; init; }

    /// <summary>Where it goes.</summary>
    public required Guid PhoneId { get; init; }

    public int Tries { get; init; }

    /// <summary>Until then nobody sends it, because somebody is doing that just now, or because it went wrong a moment ago.</summary>
    public required DateTimeOffset NotBefore { get; init; }

    /// <summary>When Google, Apple or another one took it. Nobody knows whether the person has read it.</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary>When it turned out that nobody should get it any more, for example because the person has signed out there.</summary>
    public DateTimeOffset? DroppedAt { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<Message>
    {
        public void Configure(EntityTypeBuilder<Message> builder)
        {
            builder.ToTable("messages");
            builder.Property(message => message.Id).ValueGeneratedNever();
            builder.HasOne<Notice>().WithMany().HasForeignKey(message => message.NoticeId).OnDelete(DeleteBehavior.Cascade);
            builder.HasIndex(message => message.NoticeId);
            builder.HasIndex(message => message.CustomerId);
        }
    }
}
