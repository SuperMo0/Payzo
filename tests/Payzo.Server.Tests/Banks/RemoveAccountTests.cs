using System.Data;
using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Banks.Connections;
using Payzo.Server.Modules.Banks.Contracts;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// Somebody takes an account away again. From then on Payzo can do nothing with it: the bank ends the permission, at once or
/// as soon as it answers.
/// </summary>
public sealed class RemoveAccountTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    private static readonly (string, string) Unreachable = ("Banks:Gateways:0:ServerAddress", "https://127.0.0.1:1/");

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_removed_account_is_gone_at_Payzo_and_the_bank_takes_its_permission_back()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var id = await server.IdOfAsync(number);
        var account = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine"));
        var kept = Assert.Single(await UsableAccountsOfAsync(id));
        Assert.Equal(25_000_000, await ReadAtTheBankAsync(kept)); // so the token is worth something

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(account.Id)).Status);

        Assert.Empty(await _browser.AccountsAsync());
        Assert.Equal("unknown-account", (await _browser.GetAsync($"/linked-accounts/{account.Id}/balance")).Problem);
        Assert.Equal("0", await server.LinksAtTheBankAsync(number));
        Assert.Equal(BankProblem.LinkEnded, (await Assert.ThrowsAsync<BankConnectionException>(() => ReadAtTheBankAsync(kept))).Problem);
        Assert.Equal("0/0", await server.AskAsync(
            $"select (select count(*) from banks.linked_accounts where customer_id = '{id}') || '/' || (select count(*) from banks.receiving_accounts where customer_id = '{id}')"));
    }

    [Fact]
    public async Task Whoever_removes_the_account_that_receives_money_says_first_which_other_one_does()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud", "jasmine");

        var asked = await _browser.RemoveAsync(accounts[0].Id);
        Assert.Equal((HttpStatusCode.Conflict, "choose-receiving-account"), (asked.Status, asked.Problem));
        Assert.Equal("unknown-account", (await _browser.RemoveAsync(accounts[0].Id, receiveAt: accounts[0].Id)).Problem);
        Assert.Equal("unknown-account", (await _browser.RemoveAsync(accounts[0].Id, receiveAt: $"{Guid.NewGuid()}")).Problem);
        Assert.Equal(accounts, await _browser.ShownAccountsAsync());
        Assert.Equal("3", await server.LinksAtTheBankAsync(number));

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(accounts[0].Id, receiveAt: accounts[2].Id)).Status);
        Assert.Equal([accounts[1], accounts[2] with { Receives = true, IsChosen = true }], await _browser.ShownAccountsAsync());

        // The other one receives nothing, so there is nothing to ask. Nor is there for the last one.
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(accounts[1].Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(accounts[2].Id)).Status);
        Assert.Empty(await _browser.AccountsAsync());
        Assert.Equal("0", await server.LinksAtTheBankAsync(number));
    }

    [Fact]
    public async Task An_account_goes_only_with_an_approval_for_exactly_that()
    {
        await _browser.SignUpWithNewNumberAsync();
        using var faceId = await _browser.TurnOnFaceIdAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud", "jasmine");
        var (shown, other) = (accounts[1].Id, accounts[2].Id);

        await _browser.ApproveAsync("linkAccount");
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.PostAsync("/account-removals", new { account = shown })).Status);
        Assert.Equal("wrong-pin", (await _browser.RemoveAsync(shown, pin: "999111")).Problem);
        Assert.Equal("challenge-over", (await RemoveAsync(other, null, await SignForAsync(shown, null))).Problem);
        // The other account that money would arrive in is a part of what the person saw.
        Assert.Equal("challenge-over", (await RemoveAsync(shown, other, await SignForAsync(shown, null))).Problem);
        Assert.Equal("wrong-passkey", (await RemoveAsync(shown, null, await SignForAsync(shown, other))).Problem); // it was asked about both by now
        Assert.Equal(accounts, await _browser.ShownAccountsAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(shown, null, await SignForAsync(shown, null))).Status);
        Assert.Equal([accounts[0], accounts[2]], await _browser.ShownAccountsAsync());

        async Task<object> SignForAsync(string account, string? receiveAt) => faceId.Use(await _browser.AskAsync("/account-removals/options", new { account, receiveAt }));
        Task<Answer> RemoveAsync(string account, string? receiveAt, object passkey) => _browser.PostAsync("/account-removals", new { account, receiveAt, passkey });
    }

    [Fact]
    public async Task Nobody_removes_an_account_of_somebody_else()
    {
        await _browser.SignUpWithNewNumberAsync();
        var victim = new Browser(server.Http);
        await victim.SignUpWithNewNumberAsync();
        var theirs = await victim.LinkAtAsync(server.Bank, "jasmine");

        var answer = await _browser.RemoveAsync(theirs[0].Id);
        var none = await _browser.RemoveAsync($"{Guid.NewGuid()}");

        Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), (answer.Status, answer.Problem));
        Assert.Equal((none.Status, none.Problem), (answer.Status, answer.Problem)); // so nobody learns that it is there
        Assert.Equal(theirs, await victim.ShownAccountsAsync());
    }

    /// <summary>
    /// The bank still says whose account it is, and Payzo remembers which of its customers that was. Otherwise somebody could
    /// remove their account and let a friend link theirs, under a name that isn't the friend's.
    /// </summary>
    [Fact]
    public async Task After_removing_it_the_Payzo_account_still_belongs_to_the_same_person_of_that_bank()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine"));
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(account.Id)).Status);
        await server.AskAsync($"update core.people set phone_number = 'gone-{number}' where phone_number = '{number}'", "test_bank_core");

        Assert.Equal("another-person", (await _browser.LinkAsync(server.Bank)).Problem);

        await server.AskAsync($"update core.people set phone_number = 'friend-{number}' where phone_number = '{number}'", "test_bank_core");
        await server.AskAsync($"update core.people set phone_number = '{number}' where phone_number = 'gone-{number}'", "test_bank_core");
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(server.Bank, account: Linking.UseAccount)).Status);
        Assert.Equal(account.Ending, Assert.Single(await _browser.ShownAccountsAsync(), again => again.Receives).Ending);
    }

    [Fact]
    public async Task When_the_bank_is_silent_the_account_is_gone_all_the_same_and_the_bank_hears_of_it_later()
    {
        const string name = "payzo_silent_bank";
        var database = await server.NewDatabaseAsync(name);
        await using var usual = server.Start(Waiting.InMinutes(0), database);
        var browser = new Browser(usual.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var silent = ("Banks:Gateways:0:ServerAddress", $"https://{listener.LocalEndpoint}/");
        await using var cutOff = server.Start(Waiting.InMinutes(0), database, silent);

        var answer = await browser.Copy(cutOff.Http).RemoveAsync(account.Id).WaitAsync(TimeSpan.FromSeconds(8), Cancelled);

        Assert.Equal((HttpStatusCode.NoContent, null), (answer.Status, answer.Problem));
        Assert.Empty(await browser.AccountsAsync());
        Assert.Equal("unknown-account", (await browser.GetAsync($"/linked-accounts/{account.Id}/balance")).Problem);
        Assert.Equal("1", await server.LinksAtTheBankAsync(number)); // it hasn't heard of it
        Assert.Equal("1", await server.UnusedAsync(name));

        // The person links the same account again, before the bank has heard that the first permission isn't used.
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank, account: Linking.UseAccount)).Status);
        Assert.Equal("2", await server.LinksAtTheBankAsync(number));

        // Two minutes later it is still silent. Another try fails, and that is no reason to forget it.
        var nextTry = await server.AskAsync("select try_at::text from banks.unused_permissions", name);
        await using (server.Start(Waiting.InMinutes(2), database, silent))
        {
            await Waiting.UntilAsync(async () => await server.AskAsync($"select count(*) from banks.unused_permissions where try_at > '{nextTry}'", name) == "1");
        }

        Assert.Equal("1", await server.UnusedAsync(name));

        // Later the bank answers, and another copy of the server tells it.
        var clock = Waiting.InMinutes(10);
        await using var later = server.Start(clock, database);
        await Waiting.UntilAsync(async () => await server.UnusedAsync(name) == "0", clock);
        Assert.Equal("1", await server.LinksAtTheBankAsync(number));

        // The new link works. The clock of the first copy has stood still for too long to believe a message of the bank.
        await using var now = server.Start(Waiting.InMinutes(0), database);
        var again = Assert.Single(await browser.ShownAccountsAsync());
        Assert.Equal(HttpStatusCode.OK, (await browser.Copy(now.Http).GetAsync($"/linked-accounts/{again.Id}/balance")).Status);
    }

    /// <summary>A copy that runs for a while tries again and again, and not only when it starts.</summary>
    [Fact]
    public async Task A_copy_that_is_running_tells_the_bank_too()
    {
        const string name = "payzo_running_copy";
        var database = await server.NewDatabaseAsync(name);
        var clock = Waiting.InMinutes(0);
        await using var copy = server.Start(clock, database);
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));
        await using (var cutOff = server.Start(Waiting.InMinutes(0), database, Unreachable))
        {
            Assert.Equal(HttpStatusCode.NoContent, (await browser.Copy(cutOff.Http).RemoveAsync(account.Id)).Status);
        }

        Assert.Equal("1", await server.LinksAtTheBankAsync(number));
        await Waiting.UntilAsync(async () => await server.UnusedAsync(name) == "0", clock);
        Assert.Equal("0", await server.LinksAtTheBankAsync(number));
    }

    /// <summary>A permission ends by itself after a year (ADR 0004). A bank that never comes back is no reason to keep a token for good.</summary>
    [Fact]
    public async Task What_the_bank_never_heard_of_is_forgotten_after_a_year()
    {
        const string name = "payzo_lost_bank";
        const int day = 24 * 60;
        var database = await server.NewDatabaseAsync(name);
        await using (var usual = server.Start(Waiting.InMinutes(0), database))
        await using (var cutOff = server.Start(Waiting.InMinutes(0), database, Unreachable))
        {
            var browser = new Browser(usual.Http);
            await browser.SignUpWithNewNumberAsync();
            var account = Assert.Single(await browser.LinkAtAsync(server.Bank, "jasmine"));
            Assert.Equal(HttpStatusCode.NoContent, (await browser.Copy(cutOff.Http).RemoveAsync(account.Id)).Status);
            Assert.Equal("1", await server.UnusedAsync(name));
        }

        await using (server.Start(Waiting.InMinutes(364 * day), database, Unreachable))
        {
            await Waiting.UntilAsync(async () => await server.AskAsync("select count(*) from banks.unused_permissions where try_at > now() + interval '360 days'", name) == "1");
        }

        await using (server.Start(Waiting.InMinutes(366 * day), database, Unreachable))
        {
            await Waiting.UntilAsync(async () => await server.UnusedAsync(name) == "0");
        }
    }

    /// <summary>
    /// An administrator of the database copies somebody's token to where Payzo keeps those it wants to end. It must not end
    /// a link that its owner still uses.
    /// </summary>
    [Fact]
    public async Task A_token_that_somebody_copied_there_ends_nothing_and_holds_up_no_other()
    {
        const string name = "payzo_planted_permission";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(Waiting.InMinutes(0), database);
        var browser = new Browser(copy.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        var accounts = await browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        await using (var cutOff = server.Start(Waiting.InMinutes(0), database, Unreachable))
        {
            Assert.Equal(HttpStatusCode.NoContent, (await browser.Copy(cutOff.Http).RemoveAsync(accounts[1].Id)).Status);
        }

        await server.AskAsync(
            """
            insert into banks.unused_permissions (id, bank, access, unused_since, tries, try_at)
            select gen_random_uuid(), bank, access, now() - interval '1 day', 1, now() - interval '1 day' from banks.linked_accounts
            """, name);
        Assert.Equal("2", await server.UnusedAsync(name));

        var clock = Waiting.InMinutes(2);
        await using var later = server.Start(clock, database);
        await Waiting.UntilAsync(async () => await server.UnusedAsync(name) == "1", clock); // the planted one stays, and does nothing
        Assert.Equal("1", await server.LinksAtTheBankAsync(number));
        Assert.Equal(accounts[0], Assert.Single(await browser.ShownAccountsAsync()));
    }

    /// <summary>
    /// Each of two phones removes an account and wants the money in the other one. Or one links another account while the
    /// other removes the last one there is. Or one lets the money arrive in the account that the other removes. Without turns,
    /// one of the two gets an error from the database.
    /// </summary>
    [Theory]
    [InlineData("payzo_two_removals", "remove", "unknown-account")]
    [InlineData("payzo_link_and_removal", "link", "choose-receiving-account")]
    [InlineData("payzo_choice_and_removal", "choose", "choose-receiving-account")]
    public async Task What_happens_at_the_same_moment_on_two_copies_happens_one_after_the_other(string name, string whatTheFirstDoes, string whatTheSecondHears)
    {
        var database = await server.NewDatabaseAsync(name);
        await using var first = server.Start(settings: database);
        await using var second = server.Start(settings: database);
        var browser = new Browser(first.Http);
        await browser.SignUpWithNewNumberAsync();
        var accounts = await browser.LinkAtAsync(server.Bank, whatTheFirstDoes == "link" ? ["jasmine"] : ["jasmine", "jasmine"]);
        var back = whatTheFirstDoes == "link" ? await browser.AgreeAtBankAsync(server.Bank) : null;
        var removed = accounts[whatTheFirstDoes == "choose" ? 1 : 0].Id;

        // Nobody can finish before both are there.
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything.Replace("Database=payzo;", $"Database={name};", StringComparison.Ordinal));
        await connection.OpenAsync(Cancelled);
        await using var turn = await connection.BeginTransactionAsync(Cancelled);
        await using var take = new NpgsqlCommand("select * from banks.receiving_accounts for update", connection);
        await take.ExecuteNonQueryAsync(Cancelled);
        var one = whatTheFirstDoes switch
        {
            "remove" => browser.Copy(second.Http).RemoveAsync(accounts[1].Id, receiveAt: accounts[0].Id),
            "link" => browser.Copy(second.Http).ComeBackAsync(back!),
            _ => browser.Copy(second.Http).ReceiveAtAsync(accounts[1].Id),
        };
        await server.UntilWaitingAsync(name, 1);
        var other = browser.Copy().RemoveAsync(removed, receiveAt: whatTheFirstDoes == "remove" ? accounts[1].Id : null);
        await server.UntilWaitingAsync(name, 2);
        await turn.CommitAsync(Cancelled);

        Assert.Equal((null, whatTheSecondHears), ((await one).Problem, (await other).Problem));
        var left = await browser.ShownAccountsAsync();
        Assert.Equal(whatTheFirstDoes == "remove" ? 1 : 2, left.Length);
        Assert.Contains(left, account => account.Id == removed);
        Assert.Single(left, account => account.Receives);
    }

    /// <summary>
    /// A payment is saved by another module, on a database context of its own, and needs the account to stay until then. It
    /// takes its turn over the one connection that it has: this server has no second one.
    /// </summary>
    [Fact]
    public async Task An_account_that_a_payment_needs_stays_until_the_payment_is_saved()
    {
        const string name = "payzo_needed_account";
        var (setting, database) = await server.NewDatabaseAsync(name);
        await using var usual = server.Start(settings: (setting, database));
        await using var small = server.Start(settings: (setting, $"{database};Maximum Pool Size=1;Timeout=5"));
        var browser = new Browser(usual.Http);
        await browser.SignUpWithNewNumberAsync();
        var accounts = await browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        var customer = Guid.Parse(await server.AskAsync("select distinct customer_id from banks.linked_accounts", name));
        var other = new Browser(usual.Http);
        await other.SignUpWithNewNumberAsync();

        await using var scope = small.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(customer);
        var module = scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database; // of another module than Banks
        Task<Answer> removal;
        await using (var payment = await module.BeginTransactionAsync(Cancelled))
        {
            Assert.True(await module.HoldLinkedAccountAsync(Guid.Parse(accounts[0].Id), Cancelled));
            removal = browser.RemoveAsync(accounts[0].Id, receiveAt: accounts[1].Id);
            await server.UntilWaitingAsync(name, 1);
            Assert.Single(await other.LinkAtAsync(server.Bank, "jasmine")); // nobody else waits for them
            Assert.False(removal.IsCompleted);
            await payment.CommitAsync(Cancelled);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await removal).Status);

        // The other way round: while the account goes, a payment from it waits, and then hears that it is gone.
        await browser.LinkAtAsync(server.Bank, "jasmine");
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await connection.OpenAsync(Cancelled);
        await using var pause = await connection.BeginTransactionAsync(Cancelled);
        await using var hold = new NpgsqlCommand("lock table banks.receiving_accounts in exclusive mode", connection);
        await hold.ExecuteNonQueryAsync(Cancelled);
        var remaining = (await browser.ShownAccountsAsync())[1].Id;
        removal = browser.RemoveAsync(accounts[1].Id, receiveAt: remaining);
        await server.UntilWaitingAsync(name, 1);
        await using (await module.BeginTransactionAsync(Cancelled))
        {
            var isThere = module.HoldLinkedAccountAsync(Guid.Parse(accounts[1].Id), Cancelled);
            await server.UntilWaitingAsync(name, 2);
            await pause.CommitAsync(Cancelled);

            Assert.False(await isThere);
            Assert.True(await module.HoldLinkedAccountAsync(Guid.Parse(remaining), Cancelled));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await removal).Status);
    }

    /// <summary>In such a transaction, the look at the accounts would show what was there before the wait. So it says no at once.</summary>
    [Fact]
    public async Task A_turn_is_refused_where_it_would_be_worth_nothing()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var account = Guid.Parse((await _browser.LinkAtAsync(server.Bank, "jasmine"))[0].Id);
        await using var scope = server.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(await server.IdOfAsync(number));
        var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database;

        await using (await database.BeginTransactionAsync(IsolationLevel.RepeatableRead, Cancelled))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => database.HoldLinkedAccountAsync(account, Cancelled));
        }

        await using (await database.BeginTransactionAsync(Cancelled))
        {
            Assert.True(await database.HoldLinkedAccountAsync(account, Cancelled));
        }
    }

    /// <summary>
    /// Somebody pays from an account and removes it on another phone, at the same moment. Whoever comes first gets what they want,
    /// and the other one hears why they don't. Never is there a payment without its account, and nobody waits for ever.
    /// </summary>
    [Theory]
    [InlineData("payzo_payment_first", true)]
    [InlineData("payzo_removal_first", false)]
    public async Task An_account_is_never_removed_while_a_payment_from_it_begins(string name, bool isPaymentFirst)
    {
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database); // it doesn't send, so the payment stays on its way
        await using var another = server.Start(settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var intent = await payer.IntentAsync(recipient, 50_000);

        // Whoever is first has the turn, and stands still right before the end.
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await connection.OpenAsync(Cancelled);
        await using var pause = await connection.BeginTransactionAsync(Cancelled);
        await using var hold = new NpgsqlCommand($"lock table {(isPaymentFirst ? "payments.first_results" : "banks.unused_permissions")} in share mode", connection);
        await hold.ExecuteNonQueryAsync(Cancelled);
        var first = isPaymentFirst ? PayAsync() : RemoveAsync();
        await server.UntilWaitingAsync(name, 1);
        var second = isPaymentFirst ? RemoveAsync() : PayAsync();
        await server.UntilWaitingAsync(name, 2);
        await pause.CommitAsync(Cancelled);

        Assert.Equal((null, isPaymentFirst ? "payment-underway" : "unknown-account"), ((await first).Problem, (await second).Problem));
        Assert.Equal(isPaymentFirst ? "1 1" : "0 0", await server.AskAsync(
            $"select concat_ws(' ', (select count(*) from payments.payments), (select count(*) from banks.linked_accounts where id = '{payer.Account}'))", name));

        Task<Answer> PayAsync() => payer.ApproveAsync(intent);
        Task<Answer> RemoveAsync() => payer.Browser.Copy(another.Http).RemoveAsync($"{payer.Account}");
    }

    /// <summary>A payment that is sending or being checked holds up the account that it comes from, and no other.</summary>
    [Fact]
    public async Task An_account_can_be_removed_once_no_payment_from_it_is_on_its_way()
    {
        const string name = "payzo_held_up";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        var others = await payer.Browser.LinkAtAsync(server.Bank, "cloud", "cloud");
        var payment = await payer.PayAsync(recipient, 50_000);

        foreach (var state in (string[])["sending", "checking"])
        {
            await server.AskAsync($"update payments.payments set state = '{state}' where id = '{payment}'", name);
            var refused = await payer.Browser.RemoveAsync($"{payer.Account}", receiveAt: others[1].Id);
            Assert.Equal((state, HttpStatusCode.Conflict, "payment-underway"), (state, refused.Status, refused.Problem));
        }

        Assert.Equal(3, (await payer.Browser.ShownAccountsAsync()).Length);
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.RemoveAsync(others[2].Id)).Status); // nothing comes from this one
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.RemoveAsync($"{recipient.Account}")).Status); // the payment needs nothing from it

        await server.AskAsync($"update payments.payments set state = 'settled' where id = '{payment}'", name);
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.RemoveAsync($"{payer.Account}", receiveAt: others[1].Id)).Status);
    }

    /// <summary>A double tap, or another try after the answer got lost. The app takes the second answer for a yes.</summary>
    [Fact]
    public async Task Removing_twice_at_the_same_moment_removes_once()
    {
        await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");

        var answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => _browser.Copy().RemoveAsync(accounts[1].Id)));

        Assert.Equal([null, "unknown-account", "unknown-account"], answers.Select(answer => answer.Problem).Order(StringComparer.Ordinal));
        Assert.Equal(accounts[0], Assert.Single(await _browser.ShownAccountsAsync()));
    }

    /// <summary>Such as one at a bank that Payzo doesn't reach any more. The person can't see or choose it.</summary>
    [Fact]
    public async Task An_account_that_cannot_be_used_any_more_is_in_nobodys_way()
    {
        var id = await server.IdOfAsync(await _browser.SignUpWithNewNumberAsync());
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        await server.AskAsync($"update banks.linked_accounts set bank = 'gone' where id = '{accounts[1].Id}'");
        Assert.Equal(accounts[0], Assert.Single(await _browser.ShownAccountsAsync()));

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(accounts[0].Id)).Status);
        Assert.Empty(await _browser.ShownAccountsAsync());

        // Money doesn't arrive there, so the next one that is linked takes its place.
        var next = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine"));
        Assert.True(next.Receives);
        Assert.Equal(next.Id, await server.AskAsync($"select account_id from banks.receiving_accounts where customer_id = '{id}'"));
    }

    private async Task<IReadOnlyList<UsableAccount>> UsableAccountsOfAsync(Guid id)
    {
        await using var scope = server.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
        return await scope.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(Cancelled);
    }

    /// <summary>Uses a token as somebody does who kept a copy of it.</summary>
    private async Task<long> ReadAtTheBankAsync(UsableAccount account)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var bank = scope.ServiceProvider.GetRequiredService<BankConnections>().Find(account.Bank.Id)!.Value;
        return await bank.Connection.ReadBalanceAsync(account.Access, new(account.Bank.Id, account.Number), Cancelled);
    }
}
