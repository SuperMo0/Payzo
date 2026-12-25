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

/// <summary>Tells the current customer about one step of a payment, in one way.</summary>
internal interface ITeller
{
    /// <returns>False if a message still has to go out, so that the event has to come again.</returns>
    Task<bool> TellAsync(PaymentStepped step, CancellationToken cancellationToken);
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

        var here = (await phones.FindAsync(cancellationToken)).ToDictionary(phone => phone.Id);
        var said = TextFor(news, await FindChoiceAsync(cancellationToken));
        var waiting = await messages.FindWaitingAsync(step.PaymentId, step.Step, Channel.Phone, said is null ? [] : here.Keys.Select(phone => (Guid?)phone), cancellationToken);
        if (waiting is [] || said is not var (text, words))
        {
            return true;
        }

        var content = PushContent.Write(text, words, step.PaymentId, website.Value.PublicAddress!);
        var areAllDone = true;
        foreach (var message in waiting)
        {
            areAllDone &= await messages.SendAsync(
                message, _ => SendAsync(here.GetValueOrDefault(message.PhoneId!.Value), new(message.Id, step.PaymentId, content), cancellationToken), cancellationToken);
        }

        return areAllDone;
    }

    private async Task<Choice> FindChoiceAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.FindChoiceAsync(customer.Id, cancellationToken);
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

    private async Task<SendResult> SendAsync(ReachablePhone? phone, PushNotification notification, CancellationToken cancellationToken)
    {
        // The person can have signed out there since we looked, while another phone was getting its message.
        if (phone is null || !await phones.HasAsync(phone.Id, cancellationToken))
        {
            return new(SendOutcome.NotWanted);
        }

        var result = await sender.SendAsync(phone, notification, cancellationToken);
        if (result.Outcome == SendOutcome.Gone)
        {
            await phones.ForgetAsync(phone.Id, cancellationToken);
        }

        return result;
    }
}
