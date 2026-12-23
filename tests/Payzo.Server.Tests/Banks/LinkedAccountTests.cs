using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Database;
using Payzo.Server.Modules.Banks.Linking;
using Payzo.Server.Tests.Accounts;

namespace Payzo.Server.Tests.Banks;

/// <summary>What somebody learns, or can do, who gets hold of the database but not of the server's keys.</summary>
public sealed class LinkedAccountTests(PayzoServer server)
{
    [Fact]
    public async Task A_stolen_database_gives_away_neither_the_account_nor_its_token_nor_whose_it_is()
    {
        var (_, id) = await NewCustomerWithAccountAsync();
        var account = Assert.Single(await UsableAccountsOfAsync(id));
        Assert.Equal(12, account.Number.Length);
        Assert.True(account.Access.Length > 100);
        Assert.Contains(' ', account.Name);

        foreach (var table in (string[])["linked_accounts", "bank_customers"])
        {
            using var row = JsonDocument.Parse(await server.AskAsync($"select to_jsonb(t) from banks.{table} t where customer_id = '{id}'"));
            foreach (var value in row.RootElement.EnumerateObject().Select(value => value.Value.ToString()))
            {
                byte[][] readings = Base64Url.IsValid(value) ? [Encoding.UTF8.GetBytes(value), Base64Url.DecodeFromChars(value)] : [Encoding.UTF8.GetBytes(value)];
                Assert.All(readings, reading => Assert.All([account.Number, account.Access[..40], .. account.Name.Split(' ')], secret =>
                    Assert.Equal(-1, reading.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)))));
            }
        }
    }

    /// <summary>
    /// An administrator of the database, who may change every row, moves a victim's account to another customer, and that
    /// customer's own to the victim. The first would let them pay from it. The second would send them the victim's money.
    /// </summary>
    [Fact]
    public async Task An_account_that_somebody_moved_to_another_customer_in_the_database_cannot_be_used()
    {
        var (victim, victimId) = await NewCustomerWithAccountAsync();
        var (attacker, attackerId) = await NewCustomerWithAccountAsync();
        const string someoneElse = "00000000-0000-0000-0000-000000000000";

        await ChangeAsync($"update banks.linked_accounts set customer_id = '{someoneElse}' where customer_id = '{victimId}'");
        await ChangeAsync($"update banks.linked_accounts set customer_id = '{victimId}' where customer_id = '{attackerId}'");
        await ChangeAsync($"update banks.linked_accounts set customer_id = '{attackerId}' where customer_id = '{someoneElse}'");

        Assert.Equal("1", await server.AskAsync($"select count(*) from banks.linked_accounts where customer_id = '{victimId}'"));
        Assert.Equal("1", await server.AskAsync($"select count(*) from banks.linked_accounts where customer_id = '{attackerId}'"));
        Assert.Empty(await victim.AccountsAsync());
        Assert.Empty(await attacker.AccountsAsync());

        // Back in its place it works again, so it was the move that made it useless.
        await ChangeAsync($"update banks.linked_accounts set customer_id = '{someoneElse}' where customer_id = '{victimId}'");
        await ChangeAsync($"update banks.linked_accounts set customer_id = '{victimId}' where customer_id = '{attackerId}'");
        Assert.Single(await victim.AccountsAsync());
        await ChangeAsync($"update banks.linked_accounts set customer_id = '{attackerId}' where customer_id = '{someoneElse}'");
        Assert.Single(await attacker.AccountsAsync());
    }

    /// <summary>The same, without moving a row: only what is in it.</summary>
    [Theory]
    [InlineData("account_number")]
    [InlineData("access")]
    [InlineData("name")]
    [InlineData("account_number, name, access, account_lookup, bank")]
    public async Task What_somebody_copied_from_another_customers_account_cannot_be_used(string columns)
    {
        var (victim, victimId) = await NewCustomerWithAccountAsync();
        var (_, attackerId) = await NewCustomerWithAccountAsync();

        await ChangeAsync(
            $"""
            update banks.linked_accounts set ({columns}) = (select {columns} from banks.linked_accounts where customer_id = '{attackerId}')
            where customer_id = '{victimId}'
            """);

        Assert.Empty(await victim.AccountsAsync());
    }

    /// <summary>Payers would see the husband's name while his wife gets the money.</summary>
    [Fact]
    public async Task A_name_cannot_be_copied_from_another_account_of_the_same_customer_either()
    {
        var browser = new Browser(server.Http);
        var number = await browser.SignUpWithNewNumberAsync();
        await browser.LinkAtAsync(server.Bank, "jasmine");
        var accounts = await browser.LinkAsSomebodyElseAsync(server, number, "سلمى البيت الأول");

        await ChangeAsync($"update banks.linked_accounts set name = (select name from banks.linked_accounts where id = '{accounts[0].Id}') where id = '{accounts[1].Id}'");

        Assert.Equal(accounts[0], Assert.Single(await browser.ShownAccountsAsync()));
    }

    [Fact]
    public async Task An_account_cannot_be_turned_into_one_of_another_bank()
    {
        var (customer, id) = await NewCustomerWithAccountAsync();

        await ChangeAsync($"update banks.linked_accounts set bank = 'cloud' where customer_id = '{id}'");

        Assert.Empty(await customer.AccountsAsync());
    }

    [Fact]
    public async Task The_server_can_neither_move_a_link_nor_forget_who_somebody_is_at_a_bank()
    {
        var (_, id) = await NewCustomerWithAccountAsync();
        await using var connection = new Npgsql.NpgsqlConnection(server.AppDatabase);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        foreach (var change in (string[])[
            $"update banks.linked_accounts set customer_id = '{id}'",
            "update banks.linked_accounts set account_number = 'x'",
            $"update banks.bank_customers set customer_id = '{id}'",
            "delete from banks.bank_customers"])
        {
            await using var command = new Npgsql.NpgsqlCommand(change, connection);
            var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
            Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }

        // It can delete one, and only of the customer that a request is for. Here is none.
        await using var delete = new Npgsql.NpgsqlCommand("delete from banks.linked_accounts", connection);
        Assert.Equal(0, await delete.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    private async Task<(Browser Browser, Guid Id)> NewCustomerWithAccountAsync()
    {
        var browser = new Browser(server.Http);
        var id = await server.IdOfAsync(await browser.SignUpWithNewNumberAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(server.Bank)).Status);
        return (browser, id);
    }

    private async Task<IReadOnlyList<UsableAccount>> UsableAccountsOfAsync(Guid id)
    {
        await using var scope = server.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
        return await scope.ServiceProvider.GetRequiredService<LinkedAccounts>().AllAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>An administrator can also switch off what the database checks by itself, such as whose account receives money.</summary>
    private async Task ChangeAsync(string sql) =>
        Assert.Equal("1", await server.AskAsync($"set session_replication_role = replica; with changed as ({sql} returning 1) select count(*) from changed"));
}
