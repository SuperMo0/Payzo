using System.Security.Cryptography;
using System.Text;
using BankGateway.Database;
using BankGateway.News;
using BankMessages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace BankGateway.Messages;

/// <summary>An answer that the gateway gave, kept while its question could come again.</summary>
internal sealed class GivenAnswer
{
    public required string Partner { get; init; }

    /// <summary>The number of the question, which the partner chose (<c>jti</c>).</summary>
    public required string QuestionId { get; init; }

    /// <summary>A hash of the question and of what it was about.</summary>
    public required byte[] Fingerprint { get; init; }

    /// <summary>Encrypted, because it can say what somebody has in the bank.</summary>
    public required string Answer { get; init; }

    public required DateTimeOffset ForgetAt { get; init; }
}

/// <summary>
/// Makes sure that a question that comes twice gets the first answer again, for example when that got lost on the way. And
/// that nobody uses its number for something else.
/// </summary>
/// <remarks>
/// Two equal questions at the same moment can both do the work, and one of the two answers is thrown away. For a payment,
/// only the reference in <c>ICoreSystem.BookAsync</c> prevents a second booking. What .NET has for repeats are caches
/// (output caching, <c>HybridCache</c>). They may forget an answer early, and don't notice other content under a known number.
/// </remarks>
internal sealed class GivenAnswers(GatewayDbContext database, IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("bank-gateway.given-answers");

    /// <param name="partner">Who asks.</param>
    /// <param name="question">What it asks.</param>
    /// <param name="about">Everything that has to be the same when the question comes again.</param>
    /// <param name="answer">Makes the answer.</param>
    /// <exception cref="BadMessageException">The number was used before for something else.</exception>
    public async Task<string> OnceAsync(string partner, OpenedMessage question, string about, Func<Task<string>> answer, CancellationToken cancellationToken)
    {
        var fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(about));
        if (await FindAsync() is { } before)
        {
            return before;
        }

        var kept = _protector.Protect(await answer());
        await database.Database.ExecuteSqlAsync(
            $"""
            insert into gateway.given_answers (partner, question_id, fingerprint, answer, forget_at)
            values ({partner}, {question.Id}, {fingerprint}, {kept}, {question.CountsUntil + SignedMessages.ClocksDiffer})
            on conflict do nothing
            """,
            cancellationToken);
        return (await FindAsync())!;

        async Task<string?> FindAsync()
        {
            var given = await database.GivenAnswers.AsNoTracking()
                .SingleOrDefaultAsync(one => one.Partner == partner && one.QuestionId == question.Id, cancellationToken);
            return given is null ? null
                : given.Fingerprint.AsSpan().SequenceEqual(fingerprint) ? _protector.Unprotect(given.Answer)
                : throw new BadMessageException("Its number was used before for something else.");
        }
    }
}

/// <summary>Deletes the answers whose questions don't count any more, and what partners were told by itself some time ago.</summary>
internal sealed class ForgetAnswers(GatewayDbContext database, TimeProvider time) : IJob
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await database.GivenAnswers.Where(answer => answer.ForgetAt < now).ExecuteDeleteAsync(cancellationToken);
        await database.News.Where(item => item.NotedAt < now - NewsItem.KeptFor).ExecuteDeleteAsync(cancellationToken);
    }
}
