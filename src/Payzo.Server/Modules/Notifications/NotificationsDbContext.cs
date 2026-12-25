using Microsoft.EntityFrameworkCore;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Emails;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Modules.Notifications.Telling;

namespace Payzo.Server.Modules.Notifications;

internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<Choice> Choices => Set<Choice>();

    public DbSet<Phone> Phones => Set<Phone>();

    public DbSet<PhoneAddress> PhoneAddresses => Set<PhoneAddress>();

    public DbSet<Email> Emails => Set<Email>();

    public DbSet<NewEmail> NewEmails => Set<NewEmail>();

    public DbSet<Notice> Notices => Set<Notice>();

    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new Choice.Configuration());
        modelBuilder.ApplyConfiguration(new Phone.Configuration());
        modelBuilder.ApplyConfiguration(new PhoneAddress.Configuration());
        modelBuilder.ApplyConfiguration(new Email.Configuration());
        modelBuilder.ApplyConfiguration(new NewEmail.Configuration());
        modelBuilder.ApplyConfiguration(new Notice.Configuration());
        modelBuilder.ApplyConfiguration(new Message.Configuration());
    }
}
