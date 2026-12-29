using System.Net;
using System.Text;
using System.Text.Json;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>Somebody who can pay and be paid.</summary>
/// <param name="Phone">Their number, such as +963944123456.</param>
/// <param name="Account">The id of their linked account.</param>
/// <param name="AccountNumber">Its whole number, which only their bank and the server know.</param>
internal sealed record Person(Browser Browser, string Phone, string Name, Guid Account, string AccountNumber);

/// <summary>What people do to pay, as the app does it for them.</summary>
internal static class Paying
{
    /// <summary>Signs somebody up at a copy of the server, and links an account.</summary>
    /// <param name="called">What the bank calls them, if a test wants a certain name.</param>
    /// <param name="at">The bank whose pages this copy of the server sends people to, if it isn't the usual one.</param>
    public static async Task<Person> NewPersonAsync(
        this PayzoServer server, string bank = "jasmine", HttpClient? copy = null, string? called = null, TestBankServer? at = null)
    {
        var browser = new Browser(copy ?? server.Http);
        var phone = await browser.SignUpWithNewNumberAsync();
        if (called is null)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(at ?? server.Bank, bank)).Status);
        }
        else
        {
            await browser.LinkAsSomebodyElseAsync(server, phone, called, bank);
        }

        var name = (await browser.GetAsync("/me")).Body.GetProperty("name").GetString()!;
        var account = (await browser.GetAsync("/linked-accounts")).Body[0].GetProperty("id").GetGuid();
        var number = await server.AskAsync($"select number from core.accounts join core.people on id = person_id where phone_number = '{phone}'", "test_bank_core");
        return new(browser, phone, name, account, number);
    }

    /// <summary>Sends a request with an <c>Idempotency-Key</c>, a new one unless the test says which.</summary>
    public static async Task<Answer> PostWithKeyAsync(this Browser browser, string address, object body, Guid? key = null)
    {
        using var content = new StringContent(body as string ?? JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        content.Headers.Add("Idempotency-Key", $"\"{key ?? Guid.NewGuid()}\""); // it goes along with the other headers
        return await browser.PostAsync(address, content);
    }

    /// <summary>Prepares a payment.</summary>
    public static Task<Answer> PrepareAsync(this Person payer, string phone, long amount, string? note = null, Guid? key = null) =>
        payer.Browser.PostWithKeyAsync("/payment-intents", new { fromAccountId = payer.Account, phone, amount, note }, key);

    /// <summary>Prepares a payment to whom an earlier one was for.</summary>
    public static Task<Answer> PrepareAgainAsync(this Person payer, Guid earlier, long amount) =>
        payer.Browser.PostWithKeyAsync("/payment-intents", new { fromAccountId = payer.Account, samePersonAs = earlier, amount });

    /// <summary>Prepares a payment, and gives its id.</summary>
    public static async Task<Guid> IntentAsync(this Person payer, Person recipient, long amount, string? note = null)
    {
        var intent = await payer.PrepareAsync(recipient.Phone, amount, note);
        Assert.Equal((HttpStatusCode.Created, null), (intent.Status, intent.Problem));
        return intent.Body.GetProperty("id").GetGuid();
    }

    /// <summary>Approves it with the PIN.</summary>
    public static Task<Answer> ApproveAsync(this Person payer, Guid intent, string pin = Browser.Pin, Guid? key = null) =>
        payer.Browser.PostWithKeyAsync("/payments", new { intentId = intent, pin }, key);

    /// <summary>Turns Face ID on for the phone of this person.</summary>
    public static async Task<PasskeyMaker> TurnOnFaceIdAsync(this Person person, PasskeyMaker? phone = null)
    {
        Assert.Equal(HttpStatusCode.OK, (await person.Browser.ApproveAsync("addPasskey")).Status);
        return await person.Browser.TurnOnFaceIdAsync(phone);
    }

    /// <summary>What the phone has to sign to approve a payment.</summary>
    public static Task<JsonElement> AskPhoneAsync(this Person payer, Guid intent) => payer.Browser.AskAsync("/payments/options", new { intentId = intent });

    /// <summary>Approves it with what the phone has signed.</summary>
    public static Task<Answer> ApproveWithAsync(this Person payer, Guid intent, object signed, Guid? key = null) =>
        payer.Browser.PostWithKeyAsync("/payments", new { intentId = intent, passkey = signed }, key);

    /// <summary>Approves it with Face ID or a fingerprint.</summary>
    public static async Task<Answer> ApproveAsync(this Person payer, Guid intent, PasskeyMaker phone, Guid? key = null) =>
        await payer.ApproveWithAsync(intent, phone.Use(await payer.AskPhoneAsync(intent)), key);

    /// <summary>Prepares a payment and approves it, with the PIN unless there is a phone. Gives the id of the payment.</summary>
    public static async Task<Guid> PayAsync(this Person payer, Person recipient, long amount, string? note = null, PasskeyMaker? phone = null)
    {
        var intent = await payer.IntentAsync(recipient, amount, note);
        var payment = phone is null ? await payer.ApproveAsync(intent) : await payer.ApproveAsync(intent, phone);
        Assert.Equal((HttpStatusCode.Created, null, "sending"), (payment.Status, payment.Problem, payment.Body.GetProperty("state").GetString()));
        return payment.Body.GetProperty("id").GetGuid();
    }

    /// <summary>What the person reads about a payment now.</summary>
    public static async Task<string?> StateAsync(this Person person, Guid payment)
    {
        var answer = await person.Browser.GetAsync($"/payments/{payment}");
        return answer.Status == HttpStatusCode.OK ? answer.Body.GetProperty("state").GetString() : answer.Problem;
    }

    /// <summary>The app asks again and again, until it reads this.</summary>
    public static async Task<Answer> UntilAsync(this Person person, Guid payment, string state)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        enough.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            var answer = await person.Browser.GetAsync($"/payments/{payment}");
            if (answer.Status == HttpStatusCode.OK && answer.Body.GetProperty("state").GetString() == state)
            {
                return answer;
            }

            Assert.False(enough.IsCancellationRequested, $"The payment isn't {state}: {answer.Text}");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>What is in the person's account by the bank's own books, in hundredths.</summary>
    /// <param name="at">By which clock. Money can be on its way back.</param>
    public static async Task<long> MoneyAsync(this PayzoServer server, Person person, DateTimeOffset? at = null)
    {
        var sum = await server.AskAsync(
            $"""
            with moved as (
              select case when to_account = '{person.AccountNumber}' then amount else -amount end as amount
              from core.bookings where '{person.AccountNumber}' in (from_account, to_account)
              union all
              select case when from_account = '{person.AccountNumber}' then r.amount else -r.amount end
              from core.returns r join core.bookings using (bank, partner, reference)
              where (from_account = '{person.AccountNumber}' and r.booked_at <= '{at ?? DateTimeOffset.UtcNow:O}')
                or (to_account = '{person.AccountNumber}' and (r.booked_at <= '{at ?? DateTimeOffset.UtcNow:O}' or not was_credited)))
            select (coalesce(sum(amount), 0) * 100)::bigint from moved
            """, "test_bank_core");
        return long.Parse(sum, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The entries of a payment in the ledger, one line each, such as "sending: bank/a/pending -500, bank/b/pending +500".</summary>
    public static async Task<string[]> LedgerOfAsync(this PayzoServer server, Guid payment, string database = "payzo") =>
        (await server.AskAsync(
            $"""
            select string_agg(entry, ';' order by number) from (
              select e.number, e.step || ': ' || string_agg(l.account || ' ' || to_char(l.amount, 'FMSG999999999999990'), ', ' order by l.position) as entry
              from ledger.entries e join ledger.lines l on l.entry_id = e.id where e.payment_id = '{payment}' group by e.number, e.step) entries
            """, database)).Split(';', StringSplitOptions.RemoveEmptyEntries);

    public static Task<string> StepsOfAsync(this PayzoServer server, Guid payment, string database = "payzo") =>
        server.AskAsync($"select string_agg(state, ' ' order by id) from payments.steps where payment_id = '{payment}'", database);
}
