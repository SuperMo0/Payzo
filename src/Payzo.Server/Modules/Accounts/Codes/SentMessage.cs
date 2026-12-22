using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts.Codes;

/// <summary>
/// What became of one message with a code, and what it cost. It names no customer and only a masked number, so it says
/// nothing about who uses Payzo.
/// </summary>
internal sealed class SentMessage
{
    /// <summary>Also the name of the receipt for what it was counted in (<see cref="RateLimits.KeepReceiptAsync"/>).</summary>
    public required Guid Id { get; init; }

    public required CodeChannel Channel { get; init; }

    /// <summary>Such as +963••••••456.</summary>
    public required string MaskedPhone { get; init; }

    public required CodeResult Result { get; set; }

    /// <summary>In US dollars, which is what the providers charge in.</summary>
    public required decimal CostUsd { get; set; }

    /// <summary>The provider gave the money back, because the message didn't arrive in time.</summary>
    public bool IsRefunded { get; set; }

    /// <summary>What the provider calls it, for questions to them.</summary>
    public string? ProviderId { get; set; }

    public required DateTimeOffset SentAt { get; init; }

    /// <summary>The time in the provider's newest report.</summary>
    public DateTimeOffset? ReportedAt { get; set; }

    internal sealed class Configuration : IEntityTypeConfiguration<SentMessage>
    {
        public void Configure(EntityTypeBuilder<SentMessage> builder)
        {
            builder.ToTable("sent_messages");
            builder.HasKey(message => message.Id);
            builder.Property(message => message.Id).ValueGeneratedNever();
            builder.Property(message => message.Channel).HasConversion<string>();
            builder.Property(message => message.Result).HasConversion<string>();
            builder.Property(message => message.CostUsd).HasPrecision(10, 4);
            builder.HasIndex(message => message.SentAt);
        }
    }
}

/// <summary>Writes down each message, first that it is about to go out and then what became of it.</summary>
internal sealed class SentMessages(
    AccountsDbContext database, CodeBudget budget, RateLimits limits, ReceivedCodes received, TimeProvider time, CodeLog log)
{
    /// <summary>Before it goes out, so that none is ever sent, and paid for, without a record.</summary>
    public async Task<Guid> StartAsync(ICodeSender sender, PhoneNumber phone)
    {
        var message = new SentMessage
        {
            Id = Guid.CreateVersion7(),
            Channel = sender.Channel,
            MaskedPhone = phone.Masked,
            Result = CodeResult.Sending,
            CostUsd = sender.PriceUsd,
            SentAt = time.GetUtcNow(),
        };
        await using var transaction = await database.Database.BeginTransactionAsync();
        database.SentMessages.Add(message);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        database.ChangeTracker.Clear();
        return message.Id;
    }

    public async Task FinishAsync(Guid id, Delivery delivery)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        var message = (await FindAsync(id))!;
        message.CostUsd = delivery.CostUsd;
        message.ProviderId = delivery.ProviderId;
        if (message.ReportedAt is null) // or the provider was faster and has already said more
        {
            message.Result = delivery.Result;
        }

        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        database.ChangeTracker.Clear();
    }

    /// <summary>
    /// Takes in what a provider reports. Reports can come twice and in any order: an older one changes nothing, and money
    /// comes back once.
    /// </summary>
    /// <returns>Whether there is such a message.</returns>
    public async Task<bool> ReportAsync(Guid id, CodeResult? result, bool isRefunded, DateTimeOffset at)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        if (await FindAsync(id) is not { } message)
        {
            return false;
        }

        // What has arrived can't expire any more, whatever a report says, or a stranger would get codes back that the owner has.
        var hasArrived = message.Result is CodeResult.Delivered or CodeResult.Read;
        // Two things can happen in the same second, and the later one is further down in CodeResult.
        if (result is { } said && !(hasArrived && said == CodeResult.Expired)
            && (at, said).CompareTo((message.ReportedAt ?? DateTimeOffset.MinValue, message.Result)) > 0)
        {
            message.Result = said;
            message.ReportedAt = at;
        }

        var comesBack = isRefunded && !message.IsRefunded;
        message.IsRefunded |= isRefunded;
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        if (comesBack)
        {
            await budget.RefundAsync(message.CostUsd, message.SentAt);
        }

        // The owner's phone was off, so they have no code to type. Then it doesn't count for the number either, or a stranger
        // could keep them out. A repeated report finds nothing left to give back.
        if (message.Result == CodeResult.Expired)
        {
            await received.ForgetAsync(message.Id);
            await limits.GiveBackAsync(message.Id);
        }

        log.Reported(message.Channel, message.Result);
        return true;
    }

    /// <summary>Holds the row until the end of the transaction, because a report can come while a message is still being sent.</summary>
    private Task<SentMessage?> FindAsync(Guid id) =>
        database.SentMessages.FromSql($"select * from accounts.sent_messages where id = {id} for update").SingleOrDefaultAsync();
}
