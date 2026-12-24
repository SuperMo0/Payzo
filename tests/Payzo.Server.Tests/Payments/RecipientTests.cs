using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Payments.Recipients;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>Finding out whose phone number it is, and how often somebody can.</summary>
public sealed class RecipientTests(PayzoServer server)
{
    private const string Policy = "\"new-people\";q=20;w=86400";

    [Fact]
    public async Task Whoever_wants_to_pay_sees_the_full_name_that_the_bank_has()
    {
        var (payer, _) = await NewCustomerAsync();
        var (recipient, number) = await NewCustomerAsync();
        var name = (await recipient.GetAsync("/me")).Body.GetProperty("name").GetString();
        Assert.Contains(' ', name!); // it is a full one

        foreach (var typed in (string[])[number, "0" + number[4..], $"00963 {number[4..7]} {number[7..]}"])
        {
            var found = await FindAsync(payer, typed);

            Assert.Equal((HttpStatusCode.OK, name), (found.Status, found.Body.GetProperty("name").GetString()));
            // The name, and nothing about an account, a bank or who this is in our tables.
            Assert.Equal("name", string.Join(' ', found.Body.EnumerateObject().Select(field => field.Name)));
        }
    }

    /// <summary>
    /// A couple gave one phone number to two banks, so his accounts and hers are in one Payzo account. Whoever pays has to see
    /// the name of the one who gets the money.
    /// </summary>
    [Fact]
    public async Task The_name_and_the_account_are_those_where_money_arrives_now()
    {
        var (payer, _) = await NewCustomerAsync();
        var recipient = new Browser(server.Http);
        var number = await recipient.SignUpWithNewNumberAsync();
        var his = (await recipient.LinkAtAsync(server.Bank, "jasmine", "jasmine"))[0].Name!;
        const string hers = "سلمى البيت الأول"; // the test bank gives nobody this name
        var accounts = await recipient.LinkAsSomebodyElseAsync(server, number, hers);
        await ExpectAsync(his, "jasmine");

        // The youngest of three.
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.ReceiveAtAsync(accounts[2].Id)).Status);
        await ExpectAsync(hers, "cloud");

        // And his are gone, with his name.
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.RemoveAsync(accounts[0].Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.RemoveAsync(accounts[1].Id)).Status);
        await ExpectAsync(hers, "cloud");

        async Task ExpectAsync(string name, string bank)
        {
            Assert.Equal(name, (await FindAsync(payer, number)).Body.GetProperty("name").GetString());
            Assert.Equal(name, (await recipient.GetAsync("/me")).Body.GetProperty("name").GetString());
            await using var scope = server.Services.CreateAsyncScope();
            var account = await scope.ServiceProvider.GetRequiredService<IPaymentAccounts>().FindReceivingAsync(await server.IdOfAsync(number), TestContext.Current.CancellationToken);
            Assert.Equal(bank, account!.Bank);
            Assert.Equal((await recipient.ShownAccountsAsync()).Single(one => one.Receives).Id, $"{account.Id}");
        }
    }

    /// <summary>
    /// A name stands beside an amount, on a receipt and in a warning. A bank's own system can have signs in it that nobody sees, and
    /// some of them turn around what stands beside them. The person can't help that, so their account is linked all the same.
    /// </summary>
    [Fact]
    public async Task A_name_from_a_bank_has_no_signs_in_it_that_nobody_sees()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        // The first of these signs keeps two letters apart, as people write some names. Arabic keyboards add the last one. Both stay.
        const string clean = "سلمى نور\u200Cالدين\u200F";
        // The others turn text around, break the line, or have no width, up to the tags at the far end of Unicode.
        await server.RenameAtTheBankAsync(
            recipient.Phone, "\uFEFF\u202E سل\u200Bمى\t\u2066\nنور\u200Cال\u2060\u00ADدين\u200F\u2069\U000E0041\u2028", "jasmine");
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.LinkAsync(server.Bank, "jasmine", Linking.UseAccount)).Status);

        Assert.Equal(clean, (await FindAsync(payer.Browser, recipient.Phone)).Body.GetProperty("name").GetString());
        Assert.Equal(clean, (await recipient.Browser.GetAsync("/me")).Body.GetProperty("name").GetString());
        // It is the same when it is looked at once more, right before the payment is saved.
        var payment = await payer.PayAsync(recipient, 100);
        Assert.Equal(clean, (await payer.UntilAsync(payment, "completed")).Body.GetProperty("person").GetString());
    }

    /// <summary>Money would go nowhere. The person themselves reads in the app that they have to choose another account.</summary>
    [Fact]
    public async Task Somebody_whose_receiving_account_cannot_be_used_is_not_on_Payzo_until_they_choose_another()
    {
        var (payer, _) = await NewCustomerAsync();
        var (recipient, number) = await NewCustomerAsync();
        var accounts = await recipient.LinkAtAsync(server.Bank, "cloud");
        await server.AskAsync($"update banks.linked_accounts set bank = 'gone' where id = '{accounts[0].Id}'");

        Assert.Equal((HttpStatusCode.NotFound, "not-on-payzo"), await FindAsync(payer, number) is var gone ? (gone.Status, gone.Problem) : default);

        Assert.Equal(HttpStatusCode.NoContent, (await recipient.ReceiveAtAsync(accounts[1].Id)).Status);
        Assert.Equal(HttpStatusCode.OK, (await FindAsync(payer, number)).Status);
    }

    [Fact]
    public async Task Somebody_without_a_bank_is_not_on_Payzo_yet_like_somebody_who_never_signed_up()
    {
        var (payer, _) = await NewCustomerAsync();
        var signedUp = await new Browser(server.Http).SignUpWithNewNumberAsync();

        var (withoutBank, nobody) = (await FindAsync(payer, signedUp), await FindAsync(payer, Browser.NewNumber()));

        Assert.Equal((HttpStatusCode.NotFound, "not-on-payzo"), (withoutBank.Status, withoutBank.Problem));
        Assert.Equal(WithoutTrace(nobody), WithoutTrace(withoutBank)); // not even the headers say that they are here

        static string WithoutTrace(Answer answer) => $"{answer.Status} {answer.Body.GetProperty("type")} {answer.Body.GetProperty("title")} {string.Join(',', answer.Headers.Select(header => header.Key))}";
    }

    /// <summary>A mistake in a log line must not write down who somebody is, or where they get money.</summary>
    [Fact]
    public void A_recipient_in_a_log_line_has_no_name_and_no_account()
    {
        var recipient = new Recipient(Guid.CreateVersion7(), new(Guid.CreateVersion7(), "jasmine", "100000000001", "سلمى الأحمد") { NameIsChecked = true });

        foreach (var text in (string[])[$"{recipient}", $"{recipient.Account}", $"{new SearchResult(recipient, Refusal: null)}"])
        {
            Assert.DoesNotContain("سلمى", text, StringComparison.Ordinal);
            Assert.DoesNotContain("100000000001", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Without_a_linked_bank_nobody_is_looked_up()
    {
        var (_, number) = await NewCustomerAsync();
        var curious = new Browser(server.Http);
        await curious.SignUpWithNewNumberAsync();

        foreach (var typed in (string[])[number, Browser.NewNumber()])
        {
            var refused = await FindAsync(curious, typed);
            Assert.Equal((HttpStatusCode.Conflict, "no-linked-account"), (refused.Status, refused.Problem));
        }
    }

    [Fact]
    public async Task A_day_has_twenty_new_people_and_those_without_an_account_count_too()
    {
        // This clock stands still, so all of this is on one day.
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        await using var otherCopy = server.Start(clock);
        var (payer, own) = await NewCustomerAsync();
        var (_, known) = await NewCustomerAsync();
        var (here, there) = (payer.Copy(copy.Http), payer.Copy(otherCopy.Http));

        // What isn't a search for a new person costs nothing.
        Assert.Equal("own-number", (await FindAsync(here, own)).Problem);
        Assert.Equal("invalid-phone", (await FindAsync(here, "0111234567")).Problem);
        var first = await FindAsync(here, known);
        Assert.Equal((Policy, "\"new-people\";r=19"), (HeaderOf(first, "RateLimit-Policy"), HeaderOf(first, "RateLimit")!.Split(";t=")[0]));
        Assert.Equal("\"new-people\";r=19", HeaderOf(await FindAsync(there, known), "RateLimit")!.Split(";t=")[0]); // the same person again

        // Many at the same moment, on both copies of the server, each about somebody else. Nobody has an account there.
        var answers = await Task.WhenAll(Enumerable.Range(0, 60).Select(i => FindAsync((i % 2 == 0 ? here : there).Copy(i % 2 == 0 ? copy.Http : otherCopy.Http), Browser.NewNumber())));
        Assert.Equal(19, answers.Count(answer => answer.Problem == "not-on-payzo"));
        Assert.All(answers.Where(answer => answer.Problem != "not-on-payzo"), answer =>
        {
            Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-people"), (answer.Status, answer.Problem));
            Assert.Equal("\"new-people\";r=0", HeaderOf(answer, "RateLimit")!.Split(";t=")[0]);
            Assert.InRange(int.Parse(answer.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, 86_400);
        });

        // Nobody new, not even with an account. Whoever was looked up today is still there.
        var (_, another) = await NewCustomerAsync();
        Assert.Equal("too-many-people", (await FindAsync(here, another)).Problem);
        Assert.Equal(HttpStatusCode.OK, (await FindAsync(here, known)).Status);

        // Everybody has their own twenty.
        var (somebody, _) = await NewCustomerAsync();
        Assert.Equal(HttpStatusCode.OK, (await FindAsync(somebody.Copy(copy.Http), another)).Status);
    }

    [Fact]
    public async Task The_limit_is_a_setting()
    {
        await using var copy = server.Start(settings: ("Payments:MostNewPeopleADay", "1"));
        var (payer, _) = await NewCustomerAsync();
        payer = payer.Copy(copy.Http);

        Assert.Equal("not-on-payzo", (await FindAsync(payer, Browser.NewNumber())).Problem);
        Assert.Equal("too-many-people", (await FindAsync(payer, Browser.NewNumber())).Problem);
    }

    /// <summary>Numbers are personal data, and Redis keeps them in plain text if nobody takes care.</summary>
    [Fact]
    public async Task What_counts_the_people_holds_no_phone_number()
    {
        var (payer, _) = await NewCustomerAsync();
        var number = Browser.NewNumber();
        await FindAsync(payer, number);

        var kept = await server.ReadAllOfRedisAsync();
        Assert.Contains(kept, line => line.Contains("new-people:", StringComparison.Ordinal));
        Assert.DoesNotContain(kept, line => line.Contains(number[4..], StringComparison.Ordinal));
    }

    private static Task<Answer> FindAsync(Browser payer, string typed) => payer.PostAsync("/recipients/search", new { phone = typed });

    private static string? HeaderOf(Answer answer, string name) => answer.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    /// <summary>Somebody with a bank account.</summary>
    private async Task<(Browser Browser, string Number)> NewCustomerAsync()
    {
        var browser = new Browser(server.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
        return (browser, number);
    }
}
