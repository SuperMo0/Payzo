using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using BankGateway.CoreSystem;
using Npgsql;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>Somebody with more than one account: what they see of each, and where money for them arrives.</summary>
public sealed class SeveralAccountsTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_account_has_its_bank_a_short_number_and_the_balance_of_its_own()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        Assert.Equal(["بنك الياسمين التجريبي", "بنك الياسمين التجريبي"], accounts.Select(account => account.Bank));
        Assert.All(accounts, account => Assert.Equal(4, account.Ending.Length));

        await SpendAsync(number, accounts[1].Ending, 1_250.50m);

        Assert.Equal(25_000_000, await BalanceAsync(accounts[0]));
        Assert.Equal(24_874_950, await BalanceAsync(accounts[1]));
    }

    /// <summary>
    /// Each bank keeps references of its own for people, so what both have in common is the number that this person has
    /// proven.
    /// </summary>
    [Fact]
    public async Task Another_bank_has_to_know_the_person_by_the_same_number_too()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var first = await _browser.LinkAtAsync(server.Bank, "jasmine");
        var chosen = await (await _browser.GoToBankAsync(server.Bank, "cloud")).TapAsync(Linking.OpenAccount);
        await server.AskAsync($"update core.people set phone_number = '+963955{number[^6..]}' where phone_number = '{number}' and bank = 'cloud'", "test_bank_core");

        var answer = await _browser.ComeBackAsync((await chosen.TapAsync(Linking.Agree)).Address);

        Assert.Equal((HttpStatusCode.BadRequest, "other-phone"), (answer.Status, answer.Problem));
        Assert.Equal(first, await _browser.ShownAccountsAsync());
    }

    [Fact]
    public async Task A_bank_that_says_nothing_holds_up_no_other()
    {
        // A second bank with a connection of its own, which answers while the account is linked, and then no more.
        await using var palm = server.Bank.Another(settings:
            [("Gateway:Banks:2:Id", "palm"), ("Gateway:Banks:2:Name:Ar", "بنك النخلة التجريبي"), ("Gateway:Partners:0:ReturnAddresses:1", $"{TestBankServer.ReturnTo}/palm")]);
        await palm.PrepareAsync();
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        (string, string)[] SettingsWith(string address) =>
        [
            ("Banks:Gateways:1:Id", "palm"), ("Banks:Gateways:1:IsTest", "true"),
            ("Banks:Gateways:1:Issuer", palm.Address.AbsoluteUri), ("Banks:Gateways:1:ServerAddress", address),
            ("Banks:Gateways:1:Certificate", TestBankServer.Certificate.ExportCertificatePem()),
            ("Banks:Gateways:1:Banks:0:Id", "palm"), ("Banks:Gateways:1:Banks:0:ArabicName", "بنك النخلة التجريبي"),
            ("Banks:Gateways:1:Banks:0:Abilities:0", "LiveBalance"),
        ];
        await using var copy = server.Start(settings: SettingsWith(palm.Address.AbsoluteUri));
        var browser = new Browser(copy.Http);
        await browser.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(palm, "palm")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
        await using var later = server.Start(settings: SettingsWith($"https://{silent.LocalEndpoint}/"));
        browser = browser.Copy(later.Http);
        var accounts = await browser.ShownAccountsAsync();
        Assert.Equal(["بنك النخلة التجريبي", "بنك الياسمين التجريبي"], accounts.Select(account => account.Bank));

        var asked = accounts.Select(account => browser.GetAsync($"/linked-accounts/{account.Id}/balance")).ToArray();

        Assert.Same(asked[1], await Task.WhenAny(asked));
        Assert.Equal(HttpStatusCode.OK, (await asked[1]).Status);
        Assert.False(asked[0].IsCompleted);
        Assert.Equal("bank-silent", (await asked[0]).Problem);
    }

    [Fact]
    public async Task The_first_account_receives_money_until_the_person_chooses_another()
    {
        await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud", "jasmine");
        Assert.Equal([true, false, false], Receiving(accounts));

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ReceiveAtAsync(accounts[2].Id)).Status);
        Assert.Equal([false, false, true], Receiving(await _browser.ShownAccountsAsync()));
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ReceiveAtAsync(accounts[2].Id)).Status); // asked again, because the answer got lost
        Assert.Equal([false, false, true], Receiving(await _browser.ShownAccountsAsync()));

        // Agreeing at the bank again renews a link, and changes nothing about where money arrives.
        var chosen = await (await _browser.GoToBankAsync(server.Bank)).TapAsync(Linking.UseAccount, end: accounts[0].Ending);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ComeBackAsync((await chosen.TapAsync(Linking.Agree)).Address)).Status);
        Assert.Equal([false, false, true], Receiving(await _browser.ShownAccountsAsync()));
    }

    /// <summary>A bank can have another name for the same person, or for the other half of a couple who share a number.</summary>
    [Fact]
    public async Task Each_account_has_the_name_that_its_own_bank_has_now()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var first = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine"));
        var accounts = await _browser.LinkAsSomebodyElseAsync(server, number, "سلمى البيت الأول");
        Assert.Equal([first.Name, "سلمى البيت الأول"], accounts.Select(account => account.Name));
        Assert.Contains(' ', first.Name!); // it is a full one

        // She takes another name at her bank. Payzo hears of it when she agrees there again.
        await server.RenameAtTheBankAsync(number, "سلمى البيت الثاني", "cloud");
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(server.Bank, "cloud", Linking.UseAccount)).Status);

        Assert.Equal([first.Name, "سلمى البيت الثاني"], (await _browser.ShownAccountsAsync()).Select(account => account.Name));
    }

    /// <summary>
    /// The account where money arrives can be one that Payzo can't use any more, such as one at a bank that has left the settings.
    /// Then nobody can pay this person, until they choose another. Whoever links one doesn't have to choose.
    /// </summary>
    [Theory]
    [InlineData("jasmine", Linking.UseAccount)] // the one that they have already
    [InlineData("cloud", Linking.OpenAccount)]
    public async Task Money_arrives_in_the_account_that_somebody_links_if_it_arrives_in_no_other_that_they_can_use(string bank, string account)
    {
        await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud");
        await server.AskAsync($"update banks.receiving_accounts set account_id = '{accounts[1].Id}' where account_id = '{accounts[0].Id}'");
        await server.AskAsync($"update banks.linked_accounts set bank = 'gone' where id = '{accounts[1].Id}'");
        Assert.Equal(accounts[0] with { Receives = false }, Assert.Single(await _browser.ShownAccountsAsync()));

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(server.Bank, bank, account)).Status);

        var now = await _browser.ShownAccountsAsync();
        Assert.Single(now, one => one.Receives);
        Assert.True(now[^1].Receives);
    }

    /// <summary>
    /// The server before this one didn't keep the name. The only one that we have for such an account can be somebody else's, so
    /// nobody can pay into it until its owner links it again.
    /// </summary>
    [Fact]
    public async Task An_account_without_a_name_counts_again_once_its_owner_links_it_again()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var account = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine"));
        await server.AskAsync($"update banks.linked_accounts set name = null where id = '{account.Id}'");
        Assert.Empty(await _browser.ShownAccountsAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await _browser.LinkAsync(server.Bank, account: Linking.UseAccount)).Status);

        Assert.Equal(account, Assert.Single(await _browser.ShownAccountsAsync()));
        Assert.Equal("1", await server.LinksAtTheBankAsync(number)); // and the bank has heard that the old permission isn't used
    }

    /// <summary>
    /// Whoever wants to know later who sent a customer's money somewhere else finds it in the audit log, which the server can't
    /// change.
    /// </summary>
    [Fact]
    public async Task The_audit_log_says_who_changed_where_money_arrives_and_who_removed_an_account()
    {
        var id = await server.IdOfAsync(await _browser.SignUpWithNewNumberAsync());
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud");
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ReceiveAtAsync(accounts[1].Id)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.ReceiveAtAsync(accounts[1].Id)).Status); // changes nothing
        Assert.Equal(HttpStatusCode.NoContent, (await _browser.RemoveAsync(accounts[1].Id, receiveAt: accounts[0].Id)).Status);

        var records = (await server.AskAsync($"select string_agg(what || ' ' || details, ';') from admin.audit_records where who = 'customer/{id}'")).Split(';');

        static string Record(string what, ShownAccount account, string bank) => $$"""{{what}} {"account":"{{account.Id}}","bank":"{{bank}}"}""";
        string[] expected =
        [
            Record("receiving-account-changed", accounts[0], "jasmine"), // the first one that they linked
            Record("receiving-account-changed", accounts[1], "cloud"),
            Record("receiving-account-changed", accounts[0], "jasmine"),
            Record("account-removed", accounts[1], "cloud"),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), records.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each question for Face ID is kept in Redis for five minutes. Somebody who asks about accounts that aren't theirs could
    /// otherwise fill it.
    /// </summary>
    [Fact]
    public async Task There_is_nothing_to_approve_about_an_account_that_somebody_does_not_have()
    {
        await _browser.SignUpWithNewNumberAsync();
        using var faceId = await _browser.TurnOnFaceIdAsync();
        var mine = Assert.Single(await _browser.LinkAtAsync(server.Bank, "jasmine")).Id;
        var stranger = new Browser(server.Http);
        await stranger.SignUpWithNewNumberAsync();
        var (theirs, nobodys) = (Assert.Single(await stranger.LinkAtAsync(server.Bank, "jasmine")).Id, $"{Guid.NewGuid()}");

        foreach (var other in (string[])[theirs, nobodys])
        {
            Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), await AskAsync("/receiving-account/options", new { account = other }));
            Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), await AskAsync("/account-removals/options", new { account = other }));
            Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), await AskAsync("/account-removals/options", new { account = mine, receiveAt = other }));
        }

        await _browser.AskAsync("/receiving-account/options", new { account = mine });
        var kept = await server.ReadAllOfRedisAsync();
        Assert.Contains(kept, line => line.Contains(mine, StringComparison.Ordinal));
        Assert.DoesNotContain(kept, line => line.Contains(theirs, StringComparison.Ordinal) || line.Contains(nobodys, StringComparison.Ordinal));

        async Task<(HttpStatusCode, string?)> AskAsync(string address, object body) =>
            await _browser.PostAsync(address, body) is var answer ? (answer.Status, answer.Problem) : default;
    }

    /// <summary>
    /// Whoever finds a phone that is open could otherwise send its owner's money to another account, such as one that the
    /// owner shares with somebody.
    /// </summary>
    [Fact]
    public async Task Where_money_arrives_changes_only_with_an_approval_for_exactly_that_account()
    {
        await _browser.SignUpWithNewNumberAsync();
        using var faceId = await _browser.TurnOnFaceIdAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "cloud", "jasmine");
        var (shown, other) = (accounts[1].Id, accounts[2].Id);

        await _browser.ApproveAsync("linkAccount");
        Assert.Equal(HttpStatusCode.BadRequest, (await _browser.SendAsync(HttpMethod.Put, "/receiving-account", new { account = shown })).Status);
        Assert.Equal("wrong-pin", (await _browser.ReceiveAtAsync(shown, "999111")).Problem);
        Assert.Equal("challenge-over", (await PutAsync(other, await SignForAsync(shown))).Problem);
        // The phone was asked about this account too, and what it signed is for something else.
        Assert.Equal("wrong-passkey", (await PutAsync(shown, faceId.Use(await _browser.AskAsync("/session/unlock/options")))).Problem);
        Assert.Equal([true, false, false], Receiving(await _browser.ShownAccountsAsync()));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(shown, await SignForAsync(shown))).Status);
        Assert.Equal([false, true, false], Receiving(await _browser.ShownAccountsAsync()));

        async Task<object> SignForAsync(string account) => faceId.Use(await _browser.AskAsync("/receiving-account/options", new { account }));
        Task<Answer> PutAsync(string account, object passkey) => _browser.SendAsync(HttpMethod.Put, "/receiving-account", new { account, passkey });
    }

    [Fact]
    public async Task Nobody_receives_money_in_an_account_of_somebody_else()
    {
        await _browser.SignUpWithNewNumberAsync();
        var mine = await _browser.LinkAtAsync(server.Bank, "jasmine");
        var stranger = new Browser(server.Http);
        await stranger.SignUpWithNewNumberAsync();
        var theirs = await stranger.LinkAtAsync(server.Bank, "jasmine");

        var answer = await _browser.ReceiveAtAsync(theirs[0].Id);
        var none = await _browser.ReceiveAtAsync($"{Guid.NewGuid()}");

        Assert.Equal((HttpStatusCode.NotFound, "unknown-account"), (answer.Status, answer.Problem));
        Assert.Equal((none.Status, none.Problem), (answer.Status, answer.Problem)); // so nobody learns that it is there
        Assert.Equal(mine, await _browser.ShownAccountsAsync());
        Assert.Equal(theirs, await stranger.ShownAccountsAsync());
    }

    /// <summary>
    /// The database alone would see to that. That changes of different kinds wait for each other is in
    /// <see cref="RemoveAccountTests"/>.
    /// </summary>
    [Fact]
    public async Task Choosing_many_times_at_the_same_moment_works_each_time_and_leaves_exactly_one()
    {
        await _browser.SignUpWithNewNumberAsync();
        var accounts = await _browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        await using var second = server.Start();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            _browser.Copy(i % 3 == 0 ? second.Http : server.Http).ReceiveAtAsync(accounts[i % 2].Id)));

        Assert.All(answers, answer => Assert.Equal((HttpStatusCode.NoContent, null), (answer.Status, answer.Problem)));
        Assert.Single(await _browser.ShownAccountsAsync(), account => account.Receives);
    }

    /// <summary>A mistake in the server must not leave somebody with two such accounts, or none, or a stranger's.</summary>
    [Theory]
    [InlineData("insert into banks.receiving_accounts select customer_id, id from banks.linked_accounts where id <> (select account_id from banks.receiving_accounts)", PostgresErrorCodes.UniqueViolation)]
    [InlineData("delete from banks.receiving_accounts", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("delete from banks.linked_accounts where id = (select account_id from banks.receiving_accounts)", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("update banks.receiving_accounts set account_id = '{theirs}'", PostgresErrorCodes.ForeignKeyViolation)]
    [InlineData("update banks.receiving_accounts set customer_id = '{stranger}'", PostgresErrorCodes.InsufficientPrivilege)]
    public async Task The_database_itself_wants_exactly_one_and_of_the_same_customer(string change, string refusal)
    {
        var id = await server.IdOfAsync(await _browser.SignUpWithNewNumberAsync());
        await _browser.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        var stranger = new Browser(server.Http);
        var strangersId = await server.IdOfAsync(await stranger.SignUpWithNewNumberAsync());
        var theirs = await stranger.LinkAtAsync(server.Bank, "jasmine");

        // As the server itself, for this customer.
        await using var connection = new NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(Cancelled);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        await RunAsync($"select set_config('payzo.customer_id', '{id}', true)");
        var error = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            Assert.Equal(1, await RunAsync(change.Replace("{theirs}", theirs[0].Id, StringComparison.Ordinal).Replace("{stranger}", $"{strangersId}", StringComparison.Ordinal)));
            await transaction.CommitAsync(Cancelled);
        });

        Assert.Equal(refusal, error.SqlState);
        Assert.Single(await _browser.ShownAccountsAsync(), account => account.Receives);

        async Task<int> RunAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            return await command.ExecuteNonQueryAsync(Cancelled);
        }
    }

    /// <summary>
    /// While a release goes out, the version before it still links accounts. It doesn't know that one of them receives
    /// money, and its customers have to keep to the rule all the same.
    /// </summary>
    [Fact]
    public async Task A_version_that_knows_nothing_of_this_can_still_link_an_account()
    {
        var id = await server.IdOfAsync(await _browser.SignUpWithNewNumberAsync());
        await using var connection = new NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(Cancelled);
        await using var transaction = await connection.BeginTransactionAsync(Cancelled);
        var account = Guid.CreateVersion7();
        await using var link = new NpgsqlCommand(
            $"""
            select set_config('payzo.customer_id', '{id}', true);
            insert into banks.linked_accounts (id, customer_id, bank, account_lookup, account_number, access, linked_at)
            values ('{account}', '{id}', 'jasmine', 'lookup', 'number', 'access', now());
            """,
            connection, transaction);
        await link.ExecuteNonQueryAsync(Cancelled);
        await transaction.CommitAsync(Cancelled);

        Assert.Equal($"{account}", await server.AskAsync($"select account_id from banks.receiving_accounts where customer_id = '{id}'"));
    }

    private static IEnumerable<bool> Receiving(ShownAccount[] accounts) => accounts.Select(account => account.Receives);

    private async Task<long> BalanceAsync(ShownAccount account)
    {
        var answer = await _browser.GetAsync($"/linked-accounts/{account.Id}/balance");
        Assert.Equal((HttpStatusCode.OK, null), (answer.Status, answer.Problem));
        return answer.Body.GetProperty("amount").GetInt64();
    }

    /// <summary>Money leaves this account of the person, at the bank and without Payzo.</summary>
    private async Task SpendAsync(string number, string ending, decimal amount)
    {
        var account = await server.AskAsync(
            $"select number from core.accounts join core.people on id = person_id where phone_number = '{number}' and number like '%{ending}'", "test_bank_core");
        var link = await server.Bank.AtTheCounterAsync(counter => counter.LinkAsync("jasmine", account, Cancelled));
        var booked = await server.Bank.AskCoreAsync(core => core.BookAsync(
            new("payzo", $"{Guid.NewGuid():N}", link, "jasmine", TestAccounts.TestMoney, amount, "SYP", NotAfter: DateTimeOffset.UtcNow.AddMinutes(5)), Cancelled));
        Assert.Equal(BookingOutcome.Booked, booked.Outcome);
    }
}
