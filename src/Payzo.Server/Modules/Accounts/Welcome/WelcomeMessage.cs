using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>What a person reads when they open the app, once per language.</summary>
internal sealed class WelcomeMessage
{
    public const string Arabic = "ar";
    public const string English = "en";

    /// <summary>Two-letter language code (ISO 639-1).</summary>
    public required string Language { get; init; }

    public required string Message { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<WelcomeMessage>
    {
        public void Configure(EntityTypeBuilder<WelcomeMessage> builder)
        {
            builder.HasKey(welcome => welcome.Language);
            builder.HasData(
                new WelcomeMessage { Language = Arabic, Message = "أهلاً بك في بايزو" },
                new WelcomeMessage { Language = English, Message = "Welcome to Payzo" });
        }
    }
}
