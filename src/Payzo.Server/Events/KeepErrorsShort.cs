using DotNetCore.CAP.Filter;
using DotNetCore.CAP.Messages;

namespace Payzo.Server.Events;

/// <summary>
/// Stands around everybody who is told about an event, because of two things that CAP does with an exception:
/// <list type="bullet">
/// <item>It writes its text beside the event, where it stays for weeks. The text of somebody else's exception can hold anything,
/// such as an email address. So CAP gets one of ours, which says only what kind it was. The real one is in the log, which masks
/// personal data.</item>
/// <item>It takes a cancelled task for a finished one. A worker that is just being stopped, or a provider that takes too long, would
/// then lose the message.</item>
/// </list>
/// </summary>
internal sealed partial class KeepErrorsShort(ILogger<KeepErrorsShort> logger) : SubscribeFilter
{
    public override Task OnSubscribeExceptionAsync(ExceptionContext context)
    {
        if (context.Exception is not NotDoneYetException)
        {
            CannotTell(context.DeliverMessage.GetName(), context.Exception);
            context.Exception = new NotDoneYetException(context.Exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(LogLevel.Error, "Something went wrong while telling somebody about an event ({Topic}). It is tried again.", EventName = "EventNotHandled")]
    private partial void CannotTell(string topic, Exception error);
}

/// <summary>Says that an event has to come again. Its text is stored beside the event, so it never says more than this.</summary>
/// <param name="why">A word that says nothing about a person.</param>
internal sealed class NotDoneYetException(string why) : Exception(why);
