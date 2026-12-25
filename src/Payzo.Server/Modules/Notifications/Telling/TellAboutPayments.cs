using DotNetCore.CAP;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>
/// Hears of every step that a payment takes, and tells the two people about it, each in a scope of their own. If somebody couldn't
/// be told, the event comes again, and then only what is missing goes out.
/// </summary>
internal sealed partial class TellAboutPayments(IPaymentNews payments, IServiceScopeFactory scopes, ILogger<TellAboutPayments> logger) : ICapSubscribe
{
    [CapSubscribe(PaymentStepped.Name, Group = "notifications")]
    public async Task TellAsync(PaymentStepped step, CancellationToken cancellationToken)
    {
        // The other steps are nobody's news: the payer is looking at the app, and nobody else is concerned yet.
        if (step.Step is not (PaymentSteps.Settled or PaymentSteps.Completed or PaymentSteps.Returned)
            || await payments.FindPeopleAsync(step.PaymentId, cancellationToken) is not { } people)
        {
            return;
        }

        // The phones first: an email takes longer, and nobody waits for it.
        var areTold = await TellAsync<Teller>(people.Payer, step, cancellationToken) & await TellAsync<Teller>(people.Recipient, step, cancellationToken)
            & await TellAsync<Receipts>(people.Payer, step, cancellationToken) & await TellAsync<Receipts>(people.Recipient, step, cancellationToken);
        if (!areTold)
        {
            throw new NotDoneYetException("Not everybody was told.");
        }
    }

    /// <summary>If something goes wrong with one of the two, or with one way, everybody else hears of the payment all the same.</summary>
    private async Task<bool> TellAsync<TTeller>(Guid person, PaymentStepped step, CancellationToken cancellationToken)
        where TTeller : ITeller
    {
        try
        {
            await using var scope = scopes.CreateScopeFor(person);
            return await scope.ServiceProvider.GetRequiredService<TTeller>().TellAsync(step, cancellationToken);
        }
        catch (Exception error)
        {
            if (!cancellationToken.IsCancellationRequested) // the worker is being stopped, and another one goes on
            {
                CannotTell(step.PaymentId, error);
            }

            return false;
        }
    }

    [LoggerMessage(LogLevel.Error, "Something went wrong while telling somebody about payment {PaymentId}. It is tried again.", EventName = "PersonNotTold")]
    private partial void CannotTell(Guid paymentId, Exception error);
}
