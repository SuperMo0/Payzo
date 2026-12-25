using System.Net;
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

        // The second one began before the third. But it is what happened last.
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
