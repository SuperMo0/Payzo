using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Modules.Payments.Activity;
using Payzo.Server.Tests.Accounts;
using TestBank.Controls;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What an open app asks every few seconds, to hear that money has arrived: who hears of which payment, in which order, and nothing about
/// anybody's bank.
/// </summary>
public sealed class ArrivalTests(PayzoServer server)
{
    private static readonly Wish NeverSaysThatMoneyArrived = new(SaysArrived: false);

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Whoever_gets_money_hears_of_it_once_it_has_left_and_again_once_it_is_there()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient, other) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"), await stage.NewPersonAsync());

        var first = await payer.PayAsync(recipient, 75_000);
        Assert.Empty(await ArrivalsAsync(recipient)); // it is approved, and nobody knows yet whether it leaves
        Assert.Equal("completed", await stage.TurnAsync(first));
        Assert.Equal([$"{first} completed in {payer.Name} 75000 SYP"], await ArrivalsAsync(recipient));

        await stage.TellBankAsync(payer, NeverSaysThatMoneyArrived);
        await stage.TellBankAsync(recipient, NeverSaysThatMoneyArrived);
        stage.Clock.Advance(Minute);
        var second = await payer.PayAsync(recipient, 1);
        Assert.Equal("settled", await stage.TurnAsync(second));
        await stage.TellBankAsync(payer, new());
        await stage.TellBankAsync(recipient, new());
        stage.Clock.Advance(Minute);
        var third = await payer.PayAsync(recipient, 2);
        Assert.Equal("completed", await stage.TurnAsync(third));
        var (before, after) = ($"{first} completed in {payer.Name} 75000 SYP", $"{third} completed in {payer.Name} 2 SYP");
        Assert.Equal([after, $"{second} settled in {payer.Name} 1 SYP", before], await ArrivalsAsync(recipient));

        // The second one began before the third. But it is what happened last. (Payzo wants to look at once, and that would be the same moment.)
        stage.Clock.Advance(Minute);
        await stage.WaitAsync(second, TimeSpan.FromHours(3));
        Assert.Equal([$"{second} completed in {payer.Name} 1 SYP", after, before], await ArrivalsAsync(recipient));

        // Nobody else hears of any of this, and to the payer nothing has come.
        Assert.Empty(await ArrivalsAsync(payer));
        Assert.Empty(await ArrivalsAsync(other));
    }

    [Fact]
    public async Task When_money_goes_back_both_people_hear_of_it_and_when_it_never_left_nobody_does()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));

        await stage.TellBankAsync(payer, new(Refuses: Refusal.NotEnoughMoney));
        Assert.Equal("refused", await stage.TurnAsync(await payer.PayAsync(recipient, 100)));
        Assert.Empty(await ArrivalsAsync(payer));

        await stage.TellBankAsync(payer, new(GivesBack: new(AfterSeconds: 90, Reason: "AC04")));
        var payment = await payer.PayAsync(recipient, 200);
        Assert.Equal("settled", await stage.TurnAsync(payment));
        Assert.Empty(await ArrivalsAsync(payer)); // their own money that left is no news to them
        Assert.Equal("returned", await stage.TurnAsync(payment, 2 * Minute));

        Assert.Equal([$"{payment} returned out {recipient.Name} 200 SYP"], await ArrivalsAsync(payer));
        Assert.Equal([$"{payment} returned in {payer.Name} 200 SYP"], await ArrivalsAsync(recipient));
    }

    /// <summary>
    /// The payment stays "completed", and to an app that means "you got it". So what comes back after the end is in a list of its own, each part once, with a
    /// name by which the app knows it again. And the payment leaves the list of what has arrived: an app that was opened before this release would say
    /// "you got it" once more, also to the payer.
    /// </summary>
    [Fact]
    public async Task What_goes_back_after_the_end_is_news_of_its_own_for_both_people()
    {
        await using var stage = Stage.Build(server, controls: true);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        var (first, second) = (await payer.PayAsync(recipient, 75_000), await payer.PayAsync(recipient, 200));
        await stage.TurnAsync(first);
        await stage.TurnAsync(second, TimeSpan.FromSeconds(1));
        Assert.Equal([$"{second} completed in {payer.Name} 200 SYP", $"{first} completed in {payer.Name} 75000 SYP"], await ArrivalsAsync(recipient));

        await GoesBackAsync(300);
        var changedAt = stage.Clock.GetUtcNow();
        await GoesBackAsync(100);

        foreach (var (person, direction, other) in ((Person, string, Person)[])[(payer, "out", recipient), (recipient, "in", payer)])
        {
            var parts = (await person.Browser.GetAsync("/arrivals")).Body.GetProperty("back").EnumerateArray().ToList();
            Assert.Equal(["id", "payment", "direction", "person", "amount", "paymentAmount", "currency", "changedAt"], parts[0].EnumerateObject().Select(one => one.Name));
            Assert.Equal(
                [(first, direction, other.Name, 10_000), (first, direction, other.Name, 30_000)],
                parts.Select(one => (one.GetProperty("payment").GetGuid(), one.GetProperty("direction").GetString()!, one.GetProperty("person").GetString()!, one.GetProperty("amount").GetInt64())));
            Assert.All(parts, one => Assert.Equal(75_000, one.GetProperty("paymentAmount").GetInt64()));
            Assert.Equal(2, parts.Select(one => one.GetProperty("id").GetGuid()).Distinct().Count());
            Assert.Equal(changedAt, parts[1].GetProperty("changedAt").GetDateTimeOffset());
            Assert.Equal(stage.Clock.GetUtcNow(), (await person.Browser.GetAsync($"/payments/{first}")).Body.GetProperty("changedAt").GetDateTimeOffset());
            Assert.Single((await person.Browser.GetAsync("/arrivals?limit=1")).Body.GetProperty("back").EnumerateArray());
        }

        Assert.Equal([$"{second} completed in {payer.Name} 200 SYP"], await ArrivalsAsync(recipient));
        Assert.Empty(await ArrivalsAsync(payer));

        async Task GoesBackAsync(decimal lira)
        {
            await stage.SendBackAsync(first, lira);
            await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, BankNews.Write(await stage.CameBackAsync(server, first, payer))));
            await stage.TurnAsync(first, Minute);
        }
    }

    /// <summary>The app shows it over any screen, and somebody could write "Payzo: call this number" into a note.</summary>
    [Fact]
    public async Task It_says_nothing_about_an_account_and_not_what_the_payer_wrote()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        Assert.Equal("completed", await stage.TurnAsync(await payer.PayAsync(recipient, 100, note: "Call me")));

        var answer = await recipient.Browser.GetAsync("/arrivals");

        var arrival = Assert.Single(answer.Body.GetProperty("arrivals").EnumerateArray());
        Assert.Equal(["id", "state", "direction", "person", "amount", "currency", "changedAt"], arrival.EnumerateObject().Select(one => one.Name));
        Assert.Equal(stage.Clock.GetUtcNow(), arrival.GetProperty("changedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Only_the_last_few_come_and_the_app_can_say_how_many()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync("cloud"));
        var payments = new List<Guid>();
        for (var i = 1; i <= 6; i++)
        {
            payments.Insert(0, await payer.PayAsync(recipient, 100 * i));
            Assert.Equal("completed", await stage.TurnAsync(payments[0], TimeSpan.FromSeconds(1)));
        }

        Assert.Equal(payments[..5], await IdsAsync(""));
        Assert.Equal(payments[..2], await IdsAsync("?limit=2"));
        Assert.Equal(payments, await IdsAsync("?limit=20"));
        foreach (var wrong in (string[])["0", "21", "all"])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await recipient.Browser.GetAsync($"/arrivals?limit={wrong}")).Status);
        }

        async Task<List<Guid>> IdsAsync(string query) =>
            [.. (await recipient.Browser.GetAsync($"/arrivals{query}")).Body.GetProperty("arrivals").EnumerateArray().Select(one => one.GetProperty("id").GetGuid())];
    }

    /// <summary>
    /// Every open app asks this all the time, and a shop can have a hundred thousand payments. PostgreSQL finds the last few in an index
    /// that has only these, in the right order, and reads no other row.
    /// </summary>
    [Fact]
    public async Task It_reads_only_the_last_few_also_for_somebody_with_very_many()
    {
        const string name = "payzo_many_arrivals";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        var customer = Guid.NewGuid();
        await server.AskAsync(
            $"""
            insert into payments.records (id, customer_id, payment_id, is_incoming, person, bank, account_ending, amount, currency, fee, state, approved_at, changed_at, seal)
            select gen_random_uuid(), case when i % 2 = 0 then '{customer}'::uuid else gen_random_uuid() end, gen_random_uuid(), i % 3 > 0, 'encrypted', 'jasmine', 'encrypted',
              i, 'SYP', 0, (array['completed', 'settled', 'returned', 'refused', 'checking'])[i % 5 + 1], now() - i * interval '1 minute', now() - i * interval '1 minute', 'none'
            from generate_series(1, 40000) i;
            analyze payments.records;
            """, name);
        await using var scope = copy.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(customer);
        var payments = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        await using var transaction = await payments.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var question = payments.LastArrivals(5).CreateDbCommand();
        question.CommandText = $"explain (analyze, costs off, timing off, summary off) {question.CommandText}";
        question.Transaction = transaction.GetDbTransaction();

        var plan = new List<string>();
        await using (var reader = await question.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                plan.Add(reader.GetString(0));
            }
        }

        var text = string.Join('\n', plan);
        Assert.Contains("Index Scan Backward using ix_records_customer_id_changed_at on records", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sort", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Rows Removed", text, StringComparison.Ordinal);
    }

    /// <summary>One line each, such as "019b… completed in Lama Haddad 75000 SYP".</summary>
    private static async Task<string[]> ArrivalsAsync(Person person)
    {
        var answer = await person.Browser.GetAsync("/arrivals");
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return
        [
            .. from one in answer.Body.GetProperty("arrivals").EnumerateArray()
               select string.Join(' ', ((string[])["id", "state", "direction", "person", "amount", "currency"]).Select(name => $"{one.GetProperty(name)}")),
        ];
    }
}
