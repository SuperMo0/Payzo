using System.Globalization;
using System.Security.Cryptography;
using DotNetCore.CAP;
using Microsoft.EntityFrameworkCore;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Contracts;
using Payzo.Server.Modules.Notifications.Emails;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Modules.Notifications.Wording;

namespace Payzo.Server.Modules.Notifications.Telling;

/// <summary>Hears that somebody wants a code for a new email address, and sends it in a scope of their own.</summary>
internal sealed class SendEmailCodes(IServiceScopeFactory scopes) : ICapSubscribe
{
    [CapSubscribe(EmailCodeWanted.Name, Group = "notifications")]
    public async Task SendAsync(EmailCodeWanted wanted, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateScopeFor(wanted.CustomerId);
        if (!await scope.ServiceProvider.GetRequiredService<EmailCodes>().SendAsync(wanted.CodeId, cancellationToken))
        {
            throw new NotDoneYetException("A code isn't sent yet.");
        }
    }
}

/// <summary>
/// Makes the code for the new email address of the current customer at the moment in which it goes out, and keeps only its hash. If it couldn't be
/// sent, the next try has another one.
/// </summary>
internal sealed class EmailCodes(
    NotificationsDbContext database, CurrentCustomer customer, EmailSecrets secrets, EmailWriter writer, EmailSender sender, EmailQuota quota, Messages messages, IMoney money,
    NotificationsLog log, TimeProvider time)
{
    /// <returns>False if it still has to go out, so that the event has to come again.</returns>
    public async Task<bool> SendAsync(Guid code, CancellationToken cancellationToken)
    {
        // It was sent, or the person has confirmed the address, taken it away, or asked for another code meanwhile.
        if (await FindAsync(code, cancellationToken) is not { State: CodeState.Waiting } added)
        {
            return true;
        }

        var waiting = await messages.FindWaitingAsync(code, Notice.EmailCode, Channel.Email, [null], cancellationToken);
        if (waiting is not [var message])
        {
            await ChangeAsync(code, CodeState.Failed, cancellationToken); // a worker has stopped right after its last word about it
            return true;
        }

        if (time.GetUtcNow() >= added.AskedAt + NewEmail.CodeLifetime)
        {
            await messages.DropAsync(message, cancellationToken); // nobody waits for it any more
            await ChangeAsync(code, CodeState.Failed, cancellationToken);
            return true;
        }

        using var place = sender.TakePlace();
        TryResult? last = null;
        if (place is null || !await messages.SendAsync(message, async tries => last = await SendAsync(message, tries, added, cancellationToken), cancellationToken))
        {
            return false;
        }

        // Unless it says already what became of it. If only the answers got lost, the last code is most likely there, and works.
        await ChangeAsync(code, last?.Outcome == TryOutcome.Unanswered ? CodeState.Sent : CodeState.Failed, cancellationToken);
        return true;
    }

    private async Task<TryResult> SendAsync(Message message, int tries, NewEmail added, CancellationToken cancellationToken)
    {
        if (secrets.Open(added) is not { } address)
        {
            return new(TryOutcome.NotWanted);
        }

        var digits = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        // Before it goes out: somebody can type it a second later. And also if it then doesn't, or somebody could tell by typing one that is wrong.
        if (await KeepAsync(added.CodeId, digits, cancellationToken) is not { } words)
        {
            return new(TryOutcome.NotWanted);
        }

        var result = await quota.SendCodeAsync(address, async () =>
        {
            // Each try has a name of its own. Under the same one, a mailbox could show only the first, whose code counts no more.
            using var mail = await writer.WriteAsync(address, $"{message.Id:N}.{tries}", words.ConfirmAddress(digits), words);
            return await sender.SendAsync(mail, cancellationToken);
        });
        switch (result.Outcome)
        {
            case TryOutcome.Taken or TryOutcome.TooMany:
                await ChangeAsync(added.CodeId, CodeState.Sent, CancellationToken.None);
                break;
            case TryOutcome.Gone:
                await ChangeAsync(added.CodeId, CodeState.Refused, cancellationToken);
                log.EmailRefused(customer.Id, result.Why!);
                break;
        }

        return result;
    }

    private async Task<NewEmail?> FindAsync(Guid code, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.NewEmails.AsNoTracking().SingleOrDefaultAsync(added => added.CodeId == code, cancellationToken);
    }

    /// <returns>In which language to write, or null if this code isn't wanted any more.</returns>
    private async Task<Words?> KeepAsync(Guid code, string digits, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var (kept, ends) = (secrets.HashOfCode(code, digits), time.GetUtcNow() + NewEmail.CodeLifetime);
        var isWanted = await database.NewEmails.Where(added => added.CodeId == code).ExecuteUpdateAsync(
            change => change.SetProperty(it => it.CodeHash, kept).SetProperty(it => it.CodeEndsAt, ends), cancellationToken) == 1;
        var choice = await database.FindChoiceAsync(customer.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return isWanted ? Words.In(choice.Language, money.IsTest) : null;
    }

    /// <summary>Only the first word about a code counts, and none about one that somebody has asked for since.</summary>
    private async Task ChangeAsync(Guid code, CodeState state, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.NewEmails.Where(added => added.CodeId == code && added.State == CodeState.Waiting)
            .ExecuteUpdateAsync(change => change.SetProperty(it => it.State, state), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
