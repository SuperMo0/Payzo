using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Events;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Notifications.Choices;
using Payzo.Server.Modules.Notifications.Contracts;
using Payzo.Server.Modules.Notifications.Sending;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Notifications.Emails;

internal enum CodeCheck
{
    Right,
    Wrong,

    /// <summary>It is too old, was guessed at too often, or never went out.</summary>
    Unusable,

    /// <summary>No address waits for a code.</summary>
    NothingNew,
}

/// <summary>
/// The email addresses of the current customer, for the servers: what the person does with them. A code never goes out from here, and
/// neither does anything else (<see cref="EmailCodes"/>).
/// </summary>
internal sealed class EmailAddresses(
    NotificationsDbContext database, CurrentCustomer customer, EmailSecrets secrets, Outbox outbox, RateLimits limits, IOptions<EmailSettings> settings, TimeProvider time)
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>
    /// So long everybody hears that their code is on its way. To send one takes a second or two, and to send none takes no time: with a stopwatch,
    /// somebody could tell that others have asked for the same address (<see cref="TryOutcome.TooMany"/>).
    /// </summary>
    private static readonly TimeSpan SameForAll = TimeSpan.FromSeconds(10);

    /// <returns>The address where receipts go, and the one that waits for its code.</returns>
    public async Task<(EmailResponse? Email, NewEmailResponse? New)> FindAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var email = await database.Emails.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var added = await database.NewEmails.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (
            email is not null && secrets.Open(email) is { } address ? new(address, email.GetsReceipts, email.RefusedAt is null) : null,
            added is not null && secrets.Open(added) is { } newAddress ? new(newAddress, StateOf(added), await SecondsToWaitAsync(added, newAddress)) : null);
    }

    /// <summary>What the person approves with their PIN: exactly this address, and nobody else's.</summary>
    public ApprovalSubject ApprovalFor(string address) => ApprovalSubject.ReceiptsTo(secrets.HashForApproval(address, customer.Id));

    /// <summary>Adds an address, or puts another one in the place of the one that waits. The one that is in use stays until this one is confirmed.</summary>
    /// <param name="approval">For exactly this address.</param>
    /// <param name="address">As <see cref="EmailAddress.Read"/> gives it.</param>
    /// <param name="language">What the person reads.</param>
    /// <returns>Null, or the limit that has no room.</returns>
    public async Task<RateLimit?> AddAsync(Approval approval, string address, string language, CancellationToken cancellationToken)
    {
        approval.MustBeFor(ApprovalFor(address));
        if (await CountAsync(address) is { } full)
        {
            return full;
        }

        var (code, locked) = (Guid.CreateVersion7(), secrets.LockNew(address, customer.Id).Value);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.new_emails (customer_id, address, code_id, asked_at, state) values ({customer.Id}, {locked}, {code}, {time.GetUtcNow()}, 'Waiting')
            on conflict (customer_id) do update set address = excluded.address, code_id = excluded.code_id, asked_at = excluded.asked_at, state = excluded.state,
              code_hash = null, code_ends_at = null, tries = 0
            """,
            cancellationToken);
        await database.SetLanguageAsync(customer.Id, language, cancellationToken);
        await outbox.AddAsync(database.Database, new EmailCodeWanted(customer.Id, code), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Asks for another code. Those before it are worth nothing from now on.</summary>
    /// <returns>Whether an address waits for a code at all, and the limit that has no room, if there is one.</returns>
    public async Task<(bool IsWaiting, RateLimit? Full)> AskAgainAsync(CancellationToken cancellationToken)
    {
        if (await FindNewAsync(cancellationToken) is not { } added || secrets.Open(added) is not { } address)
        {
            return (false, null);
        }

        if (await CountAsync(address) is { } full)
        {
            return (true, full);
        }

        var code = Guid.CreateVersion7();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Not if the person has taken this address away meanwhile, or has typed another one.
        var isWaiting = await database.Database.ExecuteSqlAsync(
            $"""
            update notifications.new_emails set code_id = {code}, asked_at = {time.GetUtcNow()}, state = 'Waiting', code_hash = null, code_ends_at = null, tries = 0
            where code_id = {added.CodeId}
            """,
            cancellationToken) == 1;
        if (isWaiting)
        {
            await outbox.AddAsync(database.Database, new EmailCodeWanted(customer.Id, code), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (isWaiting, null);
    }

    /// <summary>
    /// Each call uses up one try, before anything is compared. So requests at the same moment get no more than there are. A right code works for one
    /// of them, once.
    /// </summary>
    public async Task<CodeCheck> CheckCodeAsync(string digits, CancellationToken cancellationToken)
    {
        if (await TakeTryAsync(cancellationToken) is not { } added)
        {
            return await FindNewAsync(cancellationToken) is null ? CodeCheck.NothingNew : CodeCheck.Unusable;
        }

        if (!secrets.IsCode(added, digits))
        {
            return added.Tries >= NewEmail.MostTries ? CodeCheck.Unusable : CodeCheck.Wrong; // the last one says at once that no other counts
        }

        return secrets.Open(added) is { } address && await ConfirmAsync(added.CodeId, address, cancellationToken) ? CodeCheck.Right : CodeCheck.Unusable;
    }

    /// <returns>False if the person has no address in use.</returns>
    public async Task<bool> SwitchReceiptsAsync(bool isOn, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var isThere = await database.Emails.ExecuteUpdateAsync(change => change.SetProperty(it => it.GetsReceipts, isOn), cancellationToken) == 1;
        await transaction.CommitAsync(cancellationToken);
        return isThere;
    }

    /// <summary>Forgets the address in use and the one that waits.</summary>
    public async Task RemoveAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // In this order. Somebody can be confirming the one that waits at the same moment: then this waits for them here, and finds what they have
        // confirmed below. The other way round it would look there too early, and leave it.
        await database.NewEmails.ExecuteDeleteAsync(cancellationToken);
        await database.Emails.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Forgets only the one that waits.</summary>
    public async Task RemoveNewAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.NewEmails.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<NewEmail?> FindNewAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        return await database.NewEmails.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// What this person asks for. What others have asked for the same address, only the worker counts: a refusal from here would tell this one
    /// about them.
    /// </summary>
    /// <returns>Null, or the limit that has no room.</returns>
    private async Task<RateLimit?> CountAsync(string address)
    {
        var counted = await limits.TakeAllAsync([.. OfADay(address), new($"email-codes/{customer.Id}", 1, Minute)]);
        return counted.FirstOrDefault(limit => !limit.IsAllowed);
    }

    private Quota[] OfADay(string address) =>
    [
        new($"email-codes/{customer.Id}", settings.Value.MostCodesADay, Day),
        new($"email-codes/{customer.Id}/{secrets.HashOfMailbox(address, customer.Id)}", settings.Value.MostCodesADayToAddress, Day),
    ];

    /// <summary>A minute after the last one, or until the next day if this person has asked often enough today.</summary>
    private async Task<int> SecondsToWaitAsync(NewEmail added, string address)
    {
        var today = await limits.LookAsync(OfADay(address));
        var wait = today.Where(limit => !limit.IsAllowed).Select(limit => limit.EndsIn).Append(added.AskedAt + Minute - time.GetUtcNow()).Max();
        return Math.Max(0, (int)Math.Ceiling(wait.TotalSeconds));
    }

    /// <returns>Null if there is no code, or none that can still be typed.</returns>
    private async Task<NewEmail?> TakeTryAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var taken = await database.NewEmails.FromSql(
            $"""
            update notifications.new_emails set tries = tries + 1
            where tries < {NewEmail.MostTries} and code_hash is not null and code_ends_at > {time.GetUtcNow()} returning *
            """).AsNoTracking().ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return taken.SingleOrDefault();
    }

    /// <returns>False if somebody was quicker: with the same code, or with another address.</returns>
    private async Task<bool> ConfirmAsync(Guid code, string address, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.NewEmails.Where(added => added.CodeId == code).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return false;
        }

        // Receipts are on, also if they were off for the address before: that is what people add one for.
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into notifications.emails (customer_id, address, confirmed_at) values ({customer.Id}, {secrets.Lock(address, customer.Id).Value}, {time.GetUtcNow()})
            on conflict (customer_id) do update set address = excluded.address, confirmed_at = excluded.confirmed_at, gets_receipts = true, refused_at = null
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private EmailCodeState StateOf(NewEmail added)
    {
        var now = time.GetUtcNow();
        return now < added.AskedAt + SameForAll ? EmailCodeState.OnItsWay : added.State switch
        {
            CodeState.Refused => EmailCodeState.Refused,
            CodeState.Failed => EmailCodeState.NotSent,
            CodeState.Waiting => added.AskedAt + NewEmail.CodeLifetime <= now ? EmailCodeState.NotSent : EmailCodeState.OnItsWay, // the worker may be down
            _ => added.Tries >= NewEmail.MostTries || added.CodeEndsAt <= now ? EmailCodeState.Over : EmailCodeState.Sent,
        };
    }
}
