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

/// <summary>Tells the current customer what happened to a payment, in one way.</summary>
internal interface ITeller
{
    /// <returns>False if a message still has to go out, so that the event has to come again.</returns>
    Task<bool> TellAsync(PaymentStepped step, CancellationToken cancellationToken);

    /// <summary>The same for money that went back after a payment was completed, if it moved in this customer's account.</summary>
    /// <inheritdoc cref="TellAsync(PaymentStepped, CancellationToken)" path="/returns"/>
    Task<bool> TellAsync(MoneyCameBack back, CancellationToken cancellationToken);
}

/// <summary>Tells them on all phones where they want to hear of it.</summary>
internal sealed class Teller(
    NotificationsDbContext database, CurrentCustomer customer, IPaymentNews payments, NotifiedPhones phones, IPushSender sender, Messages messages, IMoney money,
    IOptions<OwnWebsite> website) : ITeller
{
    public async Task<bool> TellAsync(PaymentStepped step, CancellationToken cancellationToken)
    {
        // Events come late and in any order. If the payment has gone on since, another event tells the person how it stands now.
        if (await payments.FindAsync(step.PaymentId, cancellationToken) is not { } news || news.Step != step.Step)
        {
            return true;
        }

        var choice = await FindChoiceAsync(cancellationToken);
        var words = Words.In(choice.Language, money.IsTest);
        NotificationText? text = (news.IsIncoming, news.Step) switch
        {
            (true, PaymentSteps.Completed) when choice.MoneyReceived => words.Received(news.Amount, news.Person),
            (true, PaymentSteps.Settled) when choice.MoneyReceived => words.OnItsWay(news.Amount, news.Person),
            (true, PaymentSteps.Returned) when choice.MoneyReceived => words.WentBack(news.Amount, news.Person),
            (false, PaymentSteps.Returned) when choice.MoneyReturned => words.CameBack(news.Amount, news.Person),
            _ => null,
        };
        return await TellAsync(
            step.PaymentId, step.Step, text is null ? null : PushContent.Write(text, words, step.PaymentId, website.Value.PublicAddress!), cancellationToken);
    }

    public async Task<bool> TellAsync(MoneyCameBack back, CancellationToken cancellationToken)
    {
        if (await payments.FindBackAsync(back, cancellationToken) is not { } news)
        {
            return true;
        }

        var choice = await FindChoiceAsync(cancellationToken);
        var words = Words.In(choice.Language, money.IsTest);
        var text = news.IsIncoming
            ? choice.MoneyReturned ? words.LeftAgain(news.Amount, news.Of, news.Person) : null
            : choice.MoneyReturned ? words.PartCameBack(news.Amount, news.Of, news.Person) : null;
        return await TellAsync(
            back.PartId, Notice.MoneyBack, text is null ? null : PushContent.Write(text, words, back.PaymentId, website.Value.PublicAddress!, back.PartId), cancellationToken);
    }

    /// <param name="content">What the browser reads. Null if there is nothing that the person wants to hear.</param>
    private async Task<bool> TellAsync(Guid about, string step, string? content, CancellationToken cancellationToken)
    {
        var here = (await phones.FindAsync(cancellationToken)).ToDictionary(phone => phone.Id);
        var waiting = await messages.FindWaitingAsync(about, step, Channel.Phone, content is null ? [] : here.Keys.Select(phone => (Guid?)phone), cancellationToken);
        if (content is null)
        {
            return true;
        }

        var areAllDone = true;
        foreach (var message in waiting)
        {
            areAllDone &= await messages.SendAsync(
                message, _ => SendAsync(here.GetValueOrDefault(message.PhoneId!.Value), new(message.Id, step == Notice.MoneyBack ? Guid.Empty : about, content), cancellationToken), cancellationToken);
        }

        return areAllDone;
    }

    private async Task<Choice> FindChoiceAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.FindChoiceAsync(customer.Id, cancellationToken);
    }

    private async Task<TryResult> SendAsync(ReachablePhone? phone, PushNotification notification, CancellationToken cancellationToken)
    {
        // The person can have signed out there since we looked, while another phone was getting its message.
        if (phone is null || !await phones.HasAsync(phone.Id, cancellationToken))
        {
            return new(TryOutcome.NotWanted);
        }

        var result = await sender.SendAsync(phone, notification, cancellationToken);
        if (result.Outcome == TryOutcome.Gone)
        {
            await phones.ForgetAsync(phone.Id, cancellationToken);
        }

        return result;
    }
}
