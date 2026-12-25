using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Emails;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Modules.Notifications.Wording;
using Payzo.Server.Modules.Payments.Contracts;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>
/// Writes to the current customer when a payment of theirs is done, or came back, if they have confirmed an email address and want that. While
/// it is on its way they get none: a receipt says what is done.
/// </summary>
internal sealed class Receipts(
    NotificationsDbContext database, CurrentCustomer customer, IPaymentNews payments, EmailSecrets secrets, EmailWriter writer, EmailSender sender, EmailQuota quota,
    Messages messages, IMoney money, IOptions<OwnWebsite> website, NotificationsLog log, TimeProvider time) : ITeller
{
    public async Task<bool> TellAsync(PaymentStepped step, CancellationToken cancellationToken)
    {
        // As for phones: if the payment has gone on since, another event says how it stands now.
        if (step.Step is not (PaymentSteps.Completed or PaymentSteps.Returned) || await payments.FindAsync(step.PaymentId, cancellationToken) is not { } news
            || news.Step != step.Step || news is { Step: PaymentSteps.Returned, IsIncoming: true })
        {
            return true;
        }

        var waiting = await messages.FindWaitingAsync(
            step.PaymentId, step.Step, Channel.Email, await FindEmailAsync(cancellationToken) is null ? [] : [null], cancellationToken);
        if (waiting is not [var message])
        {
            return true;
        }

        using var place = sender.TakePlace();
        return place is not null && await messages.SendAsync(message, _ => SendAsync(message.Id, news, step.PaymentId, cancellationToken), cancellationToken);
    }

    /// <summary>Asks for the address right before the email goes out, because the person may have taken it away a moment ago.</summary>
    private async Task<TryResult> SendAsync(Guid message, PaymentNews news, Guid payment, CancellationToken cancellationToken)
    {
        if (await FindEmailAsync(cancellationToken) is not { } email || secrets.Open(email) is not { } address)
        {
            return new(TryOutcome.NotWanted);
        }

        var (words, facts) = await FindFactsAsync(news, payment, cancellationToken);
        var text = news.Step == PaymentSteps.Returned ? words.ReceiptForComingBack(facts) : news.IsIncoming ? words.ReceiptForGetting(facts) : words.ReceiptForPaying(facts);
        using var mail = await writer.WriteAsync(address, $"{message:N}", text, words);
        var result = await quota.SendReceiptAsync(customer.Id, () => sender.SendAsync(mail, cancellationToken));
        if (result.Outcome == TryOutcome.Gone)
        {
            await NoteRefusalAsync(email, cancellationToken);
            log.EmailRefused(customer.Id, result.Why!);
        }

        return result;
    }

    /// <returns>Null if receipts go nowhere.</returns>
    private async Task<Email?> FindEmailAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.Emails.AsNoTracking().SingleOrDefaultAsync(email => email.GetsReceipts && email.RefusedAt == null, cancellationToken);
    }

    private async Task<(Words Words, ReceiptFacts Facts)> FindFactsAsync(PaymentNews news, Guid payment, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var choice = await database.FindChoiceAsync(customer.Id, cancellationToken);
        return (
            Words.In(choice.Language, money.IsTest),
            new(
                news.Amount, HiddenCharacters.RemoveFrom(news.Person), news.Number, await database.Database.InDamascusAsync(news.At, cancellationToken),
                news.BackAt is { } back ? await database.Database.InDamascusAsync(back, cancellationToken) : null, new Uri(website.Value.PublicAddress!, $"/activity/{payment}")));
    }

    /// <summary>Not if the person has confirmed another one, or the same one once more, in the last seconds.</summary>
    private async Task NoteRefusalAsync(Email email, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Emails.Where(one => one.ConfirmedAt == email.ConfirmedAt).ExecuteUpdateAsync(change => change.SetProperty(it => it.RefusedAt, time.GetUtcNow()), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
