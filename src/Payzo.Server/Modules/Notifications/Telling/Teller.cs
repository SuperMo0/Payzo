using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Phones;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Modules.Notifications.Wording;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>Tells the current customer about one step of a payment, on all phones where they want to hear of it.</summary>
internal sealed class Teller(
    NotificationsDbContext database, CurrentCustomer customer, IPaymentNews payments, NotifiedPhones phones, IPushSender sender, IMoney money,
    IOptions<OwnWebsite> website, NotificationsLog log, TimeProvider time)
{
    /// <summary>How long a message is in one hand. Sending it takes a few seconds at most.</summary>
    private static readonly TimeSpan OneTry = TimeSpan.FromSeconds(30);

    /// <summary>After the first failure. It doubles each time.</summary>
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>For a message that nobody will ever take. More than one, because the next worker may have other settings.</summary>
    private const int FewTries = 3;

    /// <returns>False if a message still has to go out, so that the event has to come again.</returns>
    public async Task<bool> TellAsync(PaymentStepped step, CancellationToken cancellationToken)
    {
        // Events come late and in any order. If the payment has gone on since, another event tells the person how it stands now.
        if (await payments.FindAsync(step.PaymentId, cancellationToken) is not { } news || news.Step != step.Step)
        {
            return true;
        }

        var here = (await phones.FindAsync(cancellationToken)).ToDictionary(phone => phone.Id);
        var (waiting, choice) = await FindWaitingAsync(step, [.. here.Keys], news, cancellationToken);
        if (waiting is [] || TextFor(news, choice) is not var (text, words))
        {
            return true;
        }

        var content = PushContent.Write(text, words, step.PaymentId, website.Value.PublicAddress!);
        var areAllDone = true;
        foreach (var message in waiting)
        {
            areAllDone &= await SendAsync(message, here.GetValueOrDefault(message.PhoneId), new(message.Id, step.PaymentId, content), cancellationToken);
        }

        return areAllDone;
    }

    /// <summary>
    /// The messages that still have to go out. They are made once, together with the notice that says so. So when the event comes a second
    /// time, there are no new ones, also for a phone that was added meanwhile.
    /// </summary>
    private async Task<(IReadOnlyList<Message> Waiting, Choice Choice)> FindWaitingAsync(PaymentStepped step, Guid[] here, PaymentNews news, CancellationToken cancellationToken)
    {
        var (id, now) = (Guid.CreateVersion7(), time.GetUtcNow());
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var choice = await database.FindChoiceAsync(customer.Id, cancellationToken);
        var isNew = await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.notices (id, customer_id, payment_id, step, made_at) values ({id}, {customer.Id}, {step.PaymentId}, {step.Step}, {now})
            on conflict (customer_id, payment_id, step) do nothing
            """,
            cancellationToken) == 1;
        if (isNew)
        {
            if (TextFor(news, choice) is not null)
            {
                database.AddRange(here.Select(phone => new Message { Id = Guid.CreateVersion7(), NoticeId = id, CustomerId = customer.Id, PhoneId = phone, NotBefore = now }));
                await database.SaveChangesAsync(cancellationToken);
            }

            var old = now - Notice.KeptFor;
            await database.Notices.Where(notice => notice.MadeAt < old).ExecuteDeleteAsync(cancellationToken);
        }

        var waiting = await database.Messages.AsNoTracking()
            .Where(message => message.SentAt == null && message.DroppedAt == null
                && database.Notices.Any(notice => notice.Id == message.NoticeId && notice.PaymentId == step.PaymentId && notice.Step == step.Step))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (waiting, choice);
    }

    /// <returns>Null if there is nothing that the person wants to hear.</returns>
    private (NotificationText Text, Words Words)? TextFor(PaymentNews news, Choice choice)
    {
        var words = Words.In(choice.Language, money.IsTest);
        NotificationText? text = (news.IsIncoming, news.Step) switch
        {
            (true, PaymentSteps.Completed) when choice.MoneyReceived => words.Received(news.Amount, news.Person),
            (true, PaymentSteps.Settled) when choice.MoneyReceived => words.OnItsWay(news.Amount, news.Person),
            (true, PaymentSteps.Returned) when choice.MoneyReceived => words.NeverCame(news.Amount, news.Person),
            (false, PaymentSteps.Returned) when choice.MoneyReturned => words.CameBack(news.Amount, news.Person),
            _ => null,
        };
        return text is null ? null : (text, words);
    }

    private async Task<bool> SendAsync(Message message, ReachablePhone? phone, PushNotification notification, CancellationToken cancellationToken)
    {
        if (!await TakeAsync(message.Id, cancellationToken))
        {
            return false; // it isn't time yet, or somebody else is sending it right now
        }

        // The person can have signed out there since we looked, while another phone was getting its message.
        if (phone is null || !await phones.HasAsync(phone.Id, cancellationToken))
        {
            await DropAsync(message.Id, cancellationToken);
            return true;
        }

        var result = await sender.SendAsync(phone, notification, cancellationToken);
        switch (result.Outcome)
        {
            case PushOutcome.Taken:
                // Also if the worker is just being stopped: otherwise the person gets it a second time.
                await ChangeAsync(message.Id, change => change.SetProperty(it => it.SentAt, time.GetUtcNow()), CancellationToken.None);
                log.Finished(MessageResult.Sent);
                return true;
            case PushOutcome.Gone:
                await phones.ForgetAsync(phone.Id, cancellationToken);
                await DropAsync(message.Id, cancellationToken);
                return true;
            case PushOutcome.Refused when message.Tries + 1 >= FewTries:
                await DropAsync(message.Id, cancellationToken);
                log.NobodyTakes(message.Id, result.Why!);
                return true;
            default:
                // As long as they want to be left alone, but never so long that the event is set aside before.
                var wait = Shorter(LongestWait, Longer(FirstWait * Math.Pow(2, Math.Min(message.Tries, 10)), result.Wait ?? TimeSpan.Zero));
                await ChangeAsync(message.Id, change => change.SetProperty(it => it.NotBefore, time.GetUtcNow() + wait), CancellationToken.None);
                log.Failed(message.Id, result.Why ?? "no reason");
                return false;
        }

        static TimeSpan Longer(TimeSpan one, TimeSpan other) => one > other ? one : other;
        static TimeSpan Shorter(TimeSpan one, TimeSpan other) => one < other ? one : other;
    }

    /// <summary>Takes a message, so that no other worker sends it at the same moment. If this one stops, it can be taken again after a while.</summary>
    private async Task<bool> TakeAsync(Guid message, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isTaken = await database.Messages.Where(one => one.Id == message && one.SentAt == null && one.DroppedAt == null && one.NotBefore <= now)
            .ExecuteUpdateAsync(change => change.SetProperty(it => it.Tries, it => it.Tries + 1).SetProperty(it => it.NotBefore, now + OneTry), cancellationToken) == 1;
        await transaction.CommitAsync(cancellationToken);
        return isTaken;
    }

    private async Task DropAsync(Guid message, CancellationToken cancellationToken)
    {
        await ChangeAsync(message, change => change.SetProperty(it => it.DroppedAt, time.GetUtcNow()), cancellationToken);
        log.Finished(MessageResult.Dropped);
    }

    private async Task ChangeAsync(Guid message, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Message>> change, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Messages.Where(one => one.Id == message).ExecuteUpdateAsync(change, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
