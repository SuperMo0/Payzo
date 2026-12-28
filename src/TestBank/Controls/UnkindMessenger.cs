using System.Net;
using System.Net.Http.Headers;
using System.Xml.Linq;
using BankMessages;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using TestBank.Core;

namespace TestBank.Controls;

/// <summary>
/// Stands between the gateway and a partner, where the controls are switched on, and does with the messages about an account what somebody has told
/// the bank (<see cref="TestControls"/>). The gateway itself knows nothing of it, because real banks get that.
/// </summary>
internal sealed class UnkindMessenger(IServiceScopeFactory scopes, TimeProvider time) : DelegatingHandler
{
    /// <summary>By then, a partner that asks every minute has found out by itself.</summary>
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(90);

    /// <summary>Long enough that whatever is told a moment later gets there before it.</summary>
    private static readonly TimeSpan Overtaken = TimeSpan.FromSeconds(4);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var message = XElement.Parse(new JsonWebToken(await request.Content!.ReadAsStringAsync(cancellationToken)).GetPayloadValue<string>("message"));
        var age = time.GetUtcNow() - (DateTimeOffset)Inside(message, "CreDtTm");
        switch (await ToldAsync(message, cancellationToken))
        {
            case MessageTrouble.Never:
                return new(HttpStatusCode.NoContent); // the gateway believes that the partner has it
            case MessageTrouble.Late when age < Late:
                return NotYet(Late - age);
            case MessageTrouble.MixedUp when Turn(message) * Overtaken is var wait && age < wait:
                return NotYet(wait - age);
            case MessageTrouble.Twice:
                (await base.SendAsync(request, cancellationToken)).Dispose();
                break;
        }

        return await base.SendAsync(request, cancellationToken);
    }

    /// <summary>What came first in the bank comes last: that money left, then that it arrived, and before both how it ended or that it came back.</summary>
    private static int Turn(XElement message) =>
        IsAbout(message, IsoMessages.PaymentStatus) || message.Descendants().Any(part => part.Name.LocalName == "RtrInf") ? 0
        : Inside(message, "CdtDbtInd").Value == "CRDT" ? 1
        : 2;

    /// <summary>
    /// As if the partner had said "too early" (425, RFC 8470) about this one message. The gateway brings it again then. With 503 or 429 it would leave
    /// the partner alone altogether, and the messages of everybody else would wait too.
    /// </summary>
    private static HttpResponseMessage NotYet(TimeSpan wait) =>
        new((HttpStatusCode)425) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(Math.Ceiling(wait.TotalSeconds))) } };

    /// <returns>What somebody has told the bank about the messages of the account that speaks: that of the line, or the payer's.</returns>
    private async Task<MessageTrouble?> ToldAsync(XElement message, CancellationToken cancellationToken)
    {
        var isStatus = IsAbout(message, IsoMessages.PaymentStatus);
        var (bank, account) = (IdIn(message, isStatus ? "DbtrAgt" : "Svcr"), IdIn(message, isStatus ? "DbtrAcct" : "Acct"));
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CoreDbContext>().Behaviours.AsNoTracking()
            .Where(one => one.Bank == bank && one.AccountNumber == account).Select(one => one.Messages).SingleOrDefaultAsync(cancellationToken);
    }

    private static bool IsAbout(XElement message, string kind) => message.Name.Namespace == IsoMessages.NamespaceOf(kind);

    private static XElement Inside(XElement message, string name) => message.Descendants().First(part => part.Name.LocalName == name);

    private static string IdIn(XElement message, string name) => Inside(Inside(message, name), "Othr").Value;
}
