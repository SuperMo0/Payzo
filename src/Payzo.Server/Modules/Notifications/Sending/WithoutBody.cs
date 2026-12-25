namespace Payzo.Server.Modules.Notifications.Sending;

/// <summary>
/// Throws away what a push service writes below its status and its headers, which are all that counts here. The library would read it to the
/// end, however long that takes and however much it is. An answer that never ends would keep one of the worker's hands busy for good.
/// </summary>
internal sealed class WithoutBody : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var answer = await base.SendAsync(request, cancellationToken);
        answer.Content.Dispose();
        answer.Content = new ByteArrayContent([]);
        return answer;
    }
}
