using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Tests.Accounts;
using StackExchange.Redis;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// The app sends a request again, because it never got the answer, or somebody tapped twice. The <c>Idempotency-Key</c> makes
/// it count once.
/// </summary>
public sealed class RepeatTests(PayzoServer server)
{
    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("8a562c67-ca16-48ba-b074-65581be6f001")] // without the quotes that the draft asks for
    [InlineData("\"\"")]
    [InlineData("\"1\"")]
    [InlineData("\"{8a562c67-ca16-48ba-b074-65581be6f001}\"")]
    public async Task Without_a_good_key_nothing_is_done(string? key)
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var intent = await payer.IntentAsync(recipient, 100);

        foreach (var (address, body) in ((string, string)[])[
            ("/payment-intents", $$"""{ "fromAccountId": "{{payer.Account}}", "phone": "{{recipient.Phone}}", "amount": 100 }"""),
            ("/payments", $$"""{ "intentId": "{{intent}}", "pin": "{{Browser.Pin}}" }""")])
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            if (key is not null)
            {
                content.Headers.TryAddWithoutValidation("Idempotency-Key", key);
            }

            var refused = await payer.Browser.PostAsync(address, content);
            Assert.Equal((address, HttpStatusCode.BadRequest, "idempotency-key-missing"), (address, refused.Status, refused.Problem));
        }

        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
    }

    [Fact]
    public async Task The_same_request_again_gets_the_first_answer_again()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var (key, payKey) = (Guid.NewGuid(), Guid.NewGuid());

        var first = await payer.PrepareAsync(recipient.Phone, 100, key: key);
        var again = await payer.PrepareAsync(recipient.Phone, 100, key: key);
        Assert.Equal((HttpStatusCode.Created, first.Text), (again.Status, again.Text));

        var intent = first.Body.GetProperty("id").GetGuid();
        var paid = await payer.ApproveAsync(intent, key: payKey);
        await payer.UntilAsync(paid.Body.GetProperty("id").GetGuid(), "completed");
        var paidAgain = await payer.ApproveAsync(intent, key: payKey);
        Assert.Equal((HttpStatusCode.Created, paid.Text), (paidAgain.Status, paidAgain.Text)); // as it was then
        Assert.Equal("1 1", await server.AskAsync(
            $"select concat_ws(' ', (select count(*) from payments.intents where customer_id = i.customer_id), (select count(*) from payments.payments where customer_id = i.customer_id)) from payments.intents i where id = '{intent}'"));
    }

    [Fact]
    public async Task A_key_that_was_used_for_something_else_is_refused()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var key = Guid.NewGuid();
        var intent = (await payer.PrepareAsync(recipient.Phone, 100, key: key)).Body.GetProperty("id").GetGuid();

        foreach (var other in (Answer[])[
            await payer.PrepareAsync(recipient.Phone, 101, key: key), await payer.PrepareAsync(recipient.Phone, 100, "a note", key), await payer.ApproveAsync(intent, key: key)])
        {
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "idempotency-key-used"), (other.Status, other.Problem));
        }

        // Somebody else can have the same key by chance, and hears nothing of it.
        Assert.Equal(HttpStatusCode.Created, (await recipient.PrepareAsync(payer.Phone, 7, key: key)).Status);
        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
    }

    [Fact]
    public async Task What_was_refused_can_be_tried_again_with_the_same_key()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var (intent, key) = (await payer.IntentAsync(recipient, 100), Guid.NewGuid());

        Assert.Equal("wrong-pin", (await payer.ApproveAsync(intent, "999111", key)).Problem);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent, key: key)).Status);
    }

    /// <summary>
    /// A double tap: both requests are there before either has saved anything. One of them does the work. The other one hears
    /// that it is running, and gets the result when it asks again.
    /// </summary>
    [Fact]
    public async Task Of_two_at_the_same_moment_one_does_the_work()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var key = Guid.NewGuid();

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => (payer with { Browser = payer.Browser.Copy() }).PrepareAsync(recipient.Phone, 100, key: key)));

        var made = answers.Where(answer => answer.Status == HttpStatusCode.Created).Select(answer => answer.Text).Distinct();
        Assert.All(answers.Where(answer => answer.Status != HttpStatusCode.Created), answer => Assert.Equal((HttpStatusCode.Conflict, "request-running"), (answer.Status, answer.Problem)));
        Assert.Equal(Assert.Single(made), (await payer.PrepareAsync(recipient.Phone, 100, key: key)).Text);
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.intents where customer_id = '{await server.IdOfAsync(payer.Phone)}'"));
    }

    /// <summary>
    /// Redis only says "it is still running". Here it forgets that while the first request is at work, so a second one gets
    /// just as far. PostgreSQL keeps the key, and so only one of them counts.
    /// </summary>
    [Theory(Timeout = 60_000)]
    [InlineData("prepare")]
    [InlineData("pay")]
    public async Task It_counts_once_also_when_Redis_has_lost_everything(string what)
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var (intent, key) = (what == "pay" ? await payer.IntentAsync(recipient, 50_000) : Guid.Empty, Guid.NewGuid());

        // As long as this is open, nobody can save the first result.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        await using (var hold = new NpgsqlCommand("lock table payments.first_results in share mode", connection))
        {
            await hold.ExecuteNonQueryAsync(Cancelled);
        }

        var first = AskAsync(payer);
        await ForgetTurnAsync();
        var second = AskAsync(payer with { Browser = payer.Browser.Copy() });
        await ForgetTurnAsync(); // so this one has its turn too
        await transaction.RollbackAsync(Cancelled);

        var (one, other) = (await first, await second);
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (one.Status, other.Status));
        Assert.Equal(one.Text, other.Text);
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.first_results where key = '{key}'"));
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.intents where customer_id = '{await server.IdOfAsync(payer.Phone)}'"));
        if (what == "pay")
        {
            await payer.UntilAsync(one.Body.GetProperty("id").GetGuid(), "completed");
            Assert.Equal(24_950_000, await server.MoneyAsync(payer));
        }

        Task<Answer> AskAsync(Person person) => what == "pay" ? person.ApproveAsync(intent, key: key) : person.PrepareAsync(recipient.Phone, 50_000, key: key);

        async Task ForgetTurnAsync()
        {
            var redis = server.Services.GetRequiredService<IConnectionMultiplexer>();
            while (true)
            {
                await foreach (var name in redis.GetServers()[0].KeysAsync(pattern: $"*turn:*{key}"))
                {
                    await redis.GetDatabase().KeyDeleteAsync(name);
                    return;
                }

                await Task.Delay(20, Cancelled);
            }
        }
    }

    /// <summary>
    /// The database doesn't answer right after a request has taken its turn. The app tries again a moment later, and must not
    /// have to wait until that turn is over.
    /// </summary>
    [Fact]
    public async Task A_request_that_broke_in_the_middle_is_in_nobodys_way()
    {
        const string name = "payzo_broken_turns";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var key = Guid.NewGuid();
        await server.AskAsync("revoke select on payments.first_results from payzo_app", name);
        Assert.Equal(HttpStatusCode.InternalServerError, (await payer.PrepareAsync(recipient.Phone, 100, key: key)).Status);

        await server.AskAsync("grant select on payments.first_results to payzo_app", name);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareAsync(recipient.Phone, 100, key: key)).Status);
    }

    /// <summary>The result is kept for a day. After that, the payment itself still stands in the way of a second one.</summary>
    [Fact]
    public async Task Long_after_the_key_is_forgotten_the_same_payment_is_still_paid_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync());
        var (intent, key) = (await payer.IntentAsync(recipient, 100), Guid.NewGuid());
        var payment = (await payer.ApproveAsync(intent, key: key)).Body.GetProperty("id").GetGuid();

        clock.Advance(TimeSpan.FromHours(25));
        await payer.Browser.UnlockAsync();
        var again = await payer.ApproveAsync(intent, key: key);

        Assert.Equal((HttpStatusCode.Created, payment), (again.Status, again.Body.GetProperty("id").GetGuid()));
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.first_results where customer_id = '{await server.IdOfAsync(payer.Phone)}'")); // the old ones are gone
    }
}
