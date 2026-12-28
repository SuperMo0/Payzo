using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Modules.Notifications.Sending;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>
/// Sees to it that each message for the current customer goes out once, whether it is for a phone or an email, and that one that couldn't be
/// sent is tried again.
/// </summary>
internal sealed class Messages(NotificationsDbContext database, CurrentCustomer customer, NotificationsLog log, TimeProvider time)
{
    /// <summary>How long a message is in one hand. Sending it takes less: for an email see <c>EmailSender</c>.</summary>
    private static TimeSpan OneTry(Channel channel) => TimeSpan.FromSeconds(channel == Channel.Email ? 60 : 30);

    /// <summary>After the first failure. It doubles each time.</summary>
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>
    /// For a message that nobody will ever take, and for one that may have arrived each time. More than one, because the next worker may have other
    /// settings, and the next answer may not get lost.
    /// </summary>
    private const int FewTries = 3;

    /// <summary>
    /// The messages about something that still have to go out. They are made once, together with the notice that says so. So when the event comes
    /// a second time, there are no new ones, also for a phone or an email address that was added meanwhile.
    /// </summary>
    /// <param name="about">Which payment, which part of one that went back, or which code.</param>
    /// <param name="step">What happened to it.</param>
    /// <param name="channel">The way it goes.</param>
    /// <param name="phones">Where it goes, the first time: one message for each. Null stands for the person's email address.</param>
    public async Task<IReadOnlyList<Message>> FindWaitingAsync(Guid about, string step, Channel channel, IEnumerable<Guid?> phones, CancellationToken cancellationToken)
    {
        var (id, now) = (Guid.CreateVersion7(), time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isNew = await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.notices (id, customer_id, about_id, step, channel, made_at) values ({id}, {customer.Id}, {about}, {step}, {channel.ToString()}, {now})
            on conflict (customer_id, about_id, step, channel) do nothing
            """,
            cancellationToken) == 1;
        if (isNew)
        {
            database.AddRange(phones.Select(phone => new Message { Id = Guid.CreateVersion7(), NoticeId = id, CustomerId = customer.Id, PhoneId = phone, NotBefore = now }));
            await database.SaveChangesAsync(cancellationToken);
            var old = now - Notice.KeptFor;
            await database.Notices.Where(notice => notice.MadeAt < old).ExecuteDeleteAsync(cancellationToken);
        }

        var waiting = await database.Messages.AsNoTracking()
            .Where(message => message.SentAt == null && message.DroppedAt == null
                && database.Notices.Any(notice => notice.Id == message.NoticeId && notice.AboutId == about && notice.Step == step && notice.Channel == channel))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return waiting;
    }

    /// <summary>
    /// Whether an email about this has gone out to the current customer, or may have. Notices are forgotten after a while (<see cref="Notice.KeptFor"/>), and then
    /// nobody knows it any more.
    /// </summary>
    public async Task<bool> HasEmailedAsync(Guid about, string step, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Messages.AnyAsync(
            message => message.PhoneId == null && (message.SentAt != null || (message.Tries > 0 && message.DroppedAt == null))
                && database.Notices.Any(notice => notice.Id == message.NoticeId && notice.AboutId == about && notice.Step == step),
            cancellationToken);
    }

    /// <param name="message">One of those that wait.</param>
    /// <param name="send">Looks once more whether the person still wants it there, and sends it. It gets the number of this try, which begins with 1.</param>
    /// <returns>False if it still has to go out, so that the event has to come again.</returns>
    public async Task<bool> SendAsync(Message message, Func<int, Task<TryResult>> send, CancellationToken cancellationToken)
    {
        if (!await TakeAsync(message, cancellationToken))
        {
            return false; // it isn't time yet, or somebody else is sending it right now
        }

        var tries = message.Tries + 1;
        var result = await send(tries);
        switch (result.Outcome)
        {
            case TryOutcome.Taken:
                // Also if the worker is just being stopped: otherwise the person gets it a second time.
                await ChangeAsync(message.Id, change => change.SetProperty(it => it.SentAt, time.GetUtcNow()), CancellationToken.None);
                log.Finished(MessageResult.Sent, message.Channel);
                return true;
            case TryOutcome.Gone or TryOutcome.NotWanted or TryOutcome.TooMany:
                await DropAsync(message, cancellationToken);
                return true;
            case TryOutcome.Refused when tries >= FewTries:
                await DropAsync(message, cancellationToken);
                log.NobodyTakes(message.Id, result.Why!);
                return true;
            case TryOutcome.Unanswered when tries >= FewTries:
                await DropAsync(message, cancellationToken);
                log.NobodyAnswers(message.Id, result.Why!);
                return true;
            default:
                // As long as they want to be left alone, but never so long that the event is set aside before.
                var wait = Shorter(LongestWait, Longer(FirstWait * Math.Pow(2, Math.Min(message.Tries, 10)), result.Wait ?? TimeSpan.Zero));
                await ChangeAsync(message.Id, change => change.SetProperty(it => it.NotBefore, time.GetUtcNow() + wait), CancellationToken.None);
                log.Failed(message.Id, message.Channel, result.Why ?? "no reason");
                return false;
        }

        static TimeSpan Longer(TimeSpan one, TimeSpan other) => one > other ? one : other;
        static TimeSpan Shorter(TimeSpan one, TimeSpan other) => one < other ? one : other;
    }

    /// <summary>For one that is of no use any more.</summary>
    public async Task DropAsync(Message message, CancellationToken cancellationToken)
    {
        await ChangeAsync(message.Id, change => change.SetProperty(it => it.DroppedAt, time.GetUtcNow()), cancellationToken);
        log.Finished(MessageResult.Dropped, message.Channel);
    }

    /// <summary>Takes a message, so that no other worker sends it at the same moment. If this one stops, it can be taken again after a while.</summary>
    private async Task<bool> TakeAsync(Message message, CancellationToken cancellationToken)
    {
        var (id, now) = (message.Id, time.GetUtcNow());
        var until = now + OneTry(message.Channel);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isTaken = await database.Messages.Where(one => one.Id == id && one.SentAt == null && one.DroppedAt == null && one.NotBefore <= now)
            .ExecuteUpdateAsync(change => change.SetProperty(it => it.Tries, it => it.Tries + 1).SetProperty(it => it.NotBefore, until), cancellationToken) == 1;
        await transaction.CommitAsync(cancellationToken);
        return isTaken;
    }

    private async Task ChangeAsync(Guid message, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Message>> change, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Messages.Where(one => one.Id == message).ExecuteUpdateAsync(change, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
