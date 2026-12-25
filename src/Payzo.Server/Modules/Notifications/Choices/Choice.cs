using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Choices;

/// <summary>What a customer wants to hear of, and in which language. Without a row, it is as if they had never changed anything.</summary>
internal sealed class Choice
{
    public required Guid CustomerId { get; init; }

    /// <summary>
    /// What the person reads: <see cref="RequestLanguage.Arabic"/> or <see cref="RequestLanguage.English"/>. Whoever sends a message has no
    /// request to take it from.
    /// </summary>
    public string Language { get; init; } = RequestLanguage.Arabic;

    /// <summary>Money that comes to them: that it is on its way, that it is there, or that it went back.</summary>
    public bool MoneyReceived { get; init; } = true;

    /// <summary>Money that they sent and that came back.</summary>
    public bool MoneyReturned { get; init; } = true;

    internal sealed class Configuration : IEntityTypeConfiguration<Choice>
    {
        public void Configure(EntityTypeBuilder<Choice> builder)
        {
            builder.ToTable("choices", table => table.HasCheckConstraint("ck_choices_language", "language in ('ar', 'en')"));
            builder.HasKey(choice => choice.CustomerId);
            builder.Property(choice => choice.CustomerId).ValueGeneratedNever();
            builder.Property(choice => choice.Language).HasDefaultValue(RequestLanguage.Arabic);
            builder.Property(choice => choice.MoneyReceived).HasDefaultValue(true);
            builder.Property(choice => choice.MoneyReturned).HasDefaultValue(true);
        }
    }
}
