using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Welcome;

/// <summary>What a person reads when they open the app, once per language.</summary>
internal sealed class WelcomeMessage
{
    /// <summary>Two-letter language code (ISO 639-1).</summary>
    public required string Language { get; init; }

    public required string Message { get; init; }

    internal sealed class Configuration : IEntityTypeConfiguration<WelcomeMessage>
    {
        public void Configure(EntityTypeBuilder<WelcomeMessage> builder)
        {
            builder.HasKey(welcome => welcome.Language);
            builder.HasData(
                new WelcomeMessage { Language = RequestLanguage.Arabic, Message = "أهلاً بك في بايزو" },
                new WelcomeMessage { Language = RequestLanguage.English, Message = "Welcome to Payzo" });
        }
    }
}
