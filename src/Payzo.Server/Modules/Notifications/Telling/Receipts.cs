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
/// it is on its way they get none: a receipt says what is done. If money goes back after that, the receipt isn't the whole truth any more, so another
/// email says so.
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

        return await TellAsync(
            step.PaymentId, step.Step, isWanted: true, news.At, news.BackAt,
            (words, at, back) =>
            {
                var facts = new ReceiptFacts(news.Amount, HiddenCharacters.RemoveFrom(news.Person), news.Number, at, back, PageOf(step.PaymentId));
                return news.Step == PaymentSteps.Returned ? words.ReceiptForComingBack(facts, news.IsAccountNotUsable) : news.IsIncoming ? words.ReceiptForGetting(facts) : words.ReceiptForPaying(facts);
            },
            cancellationToken);
    }

    public async Task<bool> TellAsync(MoneyCameBack back, CancellationToken cancellationToken)
    {
        if (await payments.FindBackAsync(back, cancellationToken) is not { } news)
        {
            return true;
        }

        // The payer hears of money that comes back also without a receipt, as when all of a payment does.
        var isWanted = !news.IsIncoming || await messages.HasEmailedAsync(back.PaymentId, PaymentSteps.Completed, cancellationToken);
        return await TellAsync(
            back.PartId, Notice.MoneyBack, isWanted, news.At, news.BackAt,
            (words, at, backAt) =>
            {
                var facts = new ReceiptFacts(news.Amount, HiddenCharacters.RemoveFrom(news.Person), news.Number, at, backAt, PageOf(back.PaymentId));
                return news.IsIncoming ? words.ReceiptForLeavingAgain(facts, news.Of) : words.ReceiptForPartBack(facts, news.Of, news.IsAccountNotUsable);
            },
            cancellationToken);
    }

    private Uri PageOf(Guid payment) => new(website.Value.PublicAddress!, $"/activity/{payment}");

    /// <param name="about">The payment, or the part of it.</param>
    /// <param name="isWanted">Whether this person gets an email about it at all, if they have an address.</param>
    /// <param name="at">When the payment was approved, and when money of it came back. The email has both by the clocks in Damascus.</param>
    /// <param name="write">Finds the words, in the person's language.</param>
    private async Task<bool> TellAsync(
        Guid about, string step, bool isWanted, DateTimeOffset at, DateTimeOffset? backAt, Func<Words, DateTime, DateTime?, EmailText> write, CancellationToken cancellationToken)
    {
        var waiting = await messages.FindWaitingAsync(
            about, step, Channel.Email, !isWanted || await FindEmailAsync(cancellationToken) is null ? [] : [null], cancellationToken);
        if (waiting is not [var message])
        {
            return true;
        }

        using var place = sender.TakePlace();
        return place is not null && await messages.SendAsync(message, _ => SendAsync(message.Id, at, backAt, write, cancellationToken), cancellationToken);
    }

    /// <summary>Asks for the address right before the email goes out, because the person may have taken it away a moment ago.</summary>
    private async Task<TryResult> SendAsync(Guid message, DateTimeOffset at, DateTimeOffset? backAt, Func<Words, DateTime, DateTime?, EmailText> write, CancellationToken cancellationToken)
    {
        if (await FindEmailAsync(cancellationToken) is not { } email || secrets.Open(email) is not { } address)
        {
            return new(TryOutcome.NotWanted);
        }

        var (words, text) = await WriteAsync(at, backAt, write, cancellationToken);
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

    private async Task<(Words Words, EmailText Text)> WriteAsync(
        DateTimeOffset at, DateTimeOffset? backAt, Func<Words, DateTime, DateTime?, EmailText> write, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var words = Words.In((await database.FindChoiceAsync(customer.Id, cancellationToken)).Language, money.IsTest);
        return (words, write(words, await database.Database.InDamascusAsync(at, cancellationToken), backAt is { } back ? await database.Database.InDamascusAsync(back, cancellationToken) : null));
    }

    /// <summary>Not if the person has confirmed another one, or the same one once more, in the last seconds.</summary>
    private async Task NoteRefusalAsync(Email email, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Emails.Where(one => one.ConfirmedAt == email.ConfirmedAt).ExecuteUpdateAsync(change => change.SetProperty(it => it.RefusedAt, time.GetUtcNow()), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
