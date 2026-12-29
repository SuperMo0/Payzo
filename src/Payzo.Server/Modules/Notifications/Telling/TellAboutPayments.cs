using DotNetCore.CAP;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Payments.Contracts;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>
/// Hears of every step that a payment takes, and of money that goes back after a payment was completed, and tells the two people about it, each in a scope of
/// their own. If the money goes to an account of somebody who isn't on Payzo, there is only one. If somebody couldn't be told, the event comes again, and
/// then only what is missing goes out.
/// </summary>
internal sealed partial class TellAboutPayments(IPaymentNews payments, IServiceScopeFactory scopes, ILogger<TellAboutPayments> logger) : ICapSubscribe
{
    // The other steps are nobody's news: the payer is looking at the app, and nobody else is concerned yet.
    [CapSubscribe(PaymentStepped.Name, Group = "notifications")]
    public Task TellAsync(PaymentStepped step, CancellationToken cancellationToken) => step.Step is PaymentSteps.Settled or PaymentSteps.Completed or PaymentSteps.Returned
        ? TellBothAsync(step.PaymentId, teller => teller.TellAsync(step, cancellationToken), cancellationToken)
        : Task.CompletedTask;

    /// <summary>It concerns only one of the two. Which one, their own rows say: the other one finds nothing.</summary>
    [CapSubscribe(MoneyCameBack.Name, Group = "notifications")]
    public Task TellAsync(MoneyCameBack back, CancellationToken cancellationToken) =>
        TellBothAsync(back.PaymentId, teller => teller.TellAsync(back, cancellationToken), cancellationToken);

    private async Task TellBothAsync(Guid payment, Func<ITeller, Task<bool>> tell, CancellationToken cancellationToken)
    {
        if (await payments.FindPeopleAsync(payment, cancellationToken) is not { } people)
        {
            return;
        }

        // The phones first: an email takes longer, and nobody waits for it.
        var areTold = await TryAsync<Teller>(people.Payer) & await TryAsync<Teller>(people.Recipient) & await TryAsync<Receipts>(people.Payer) & await TryAsync<Receipts>(people.Recipient);
        if (!areTold)
        {
            throw new NotDoneYetException("Not everybody was told.");
        }

        // If something goes wrong with one of the two, or with one way, everybody else hears of the payment all the same.
        async Task<bool> TryAsync<TTeller>(Guid? person)
            where TTeller : ITeller
        {
            if (person is not { } id)
            {
                return false;
            }

            try
            {
                await using var scope = scopes.CreateScopeFor(id);
                return await tell(scope.ServiceProvider.GetRequiredService<TTeller>());
            }
            catch (Exception error)
            {
                if (!cancellationToken.IsCancellationRequested) // the worker is being stopped, and another one goes on
                {
                    CannotTell(payment, error);
                }

                return false;
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Something went wrong while telling somebody about payment {PaymentId}. It is tried again.", EventName = "PersonNotTold")]
    private partial void CannotTell(Guid paymentId, Exception error);
}
