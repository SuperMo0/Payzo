using System.Net;
using BankGateway.CoreSystem;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Tests.Accounts;
using TestBank.Core;

namespace Payzo.Server.Tests.Banks;

/// <summary>One of a person's accounts, as the app gets it.</summary>
/// <param name="CanReceive">Whether money can arrive there at all.</param>
/// <param name="IsChosen">Whether the person has said that it should arrive there.</param>
internal sealed record ShownAccount(string Id, string Bank, string Ending, bool Receives, bool CanReceive, bool IsChosen, string? Name);

/// <summary>What a person does to link an account, with the app on one side and the bank's pages on the other.</summary>
internal static class Linking
{
    public const string OpenAccount = "افتح حساباً تجريبياً";
    public const string UseAccount = "المتابعة بحساب";
    public const string Agree = "أوافق";
    public const string Cancel = "إلغاء";

    /// <summary>Approves it with the PIN, asks Payzo for the way to a bank, and opens it.</summary>
    public static async Task<BankPage> GoToBankAsync(this Browser browser, TestBankServer bank, string id = "jasmine")
    {
        Assert.Equal(HttpStatusCode.OK, (await browser.ApproveAsync("linkAccount")).Status);
        var started = await browser.PostAsync("/bank-links", new { bankId = id });
        Assert.Equal((HttpStatusCode.OK, null), (started.Status, started.Problem));
        return await BankPage.OpenAsync(bank.NewClient(), new Uri(started.Body.GetProperty("address").GetString()!));
    }

    /// <summary>Does everything at the bank with one tap for an account and one to agree. Answers where the person is then.</summary>
    public static async Task<Uri> AgreeAtBankAsync(
        this Browser browser, TestBankServer bank, string id = "jasmine", string account = OpenAccount, string agree = Agree)
    {
        var chosen = await (await browser.GoToBankAsync(bank, id)).TapAsync(account);
        return (await chosen.TapAsync(agree)).Address;
    }

    /// <summary>The page of the app hands over what is in its address, as somebody might have changed it.</summary>
    public static Task<Answer> ComeBackAsync(this Browser browser, Uri address, params (string Name, string? Value)[] changed)
    {
        var answer = QueryHelpers.ParseQuery(address.Query).ToDictionary(one => one.Key, one => (string?)one.Value);
        answer["connection"] = address.Segments[^1];
        foreach (var (name, value) in changed)
        {
            answer[name] = value;
        }

        string[] sent = ["connection", "code", "state", "iss", "error"];
        return browser.PostAsync("/bank-links/answer", sent.ToDictionary(name => name, name => answer.GetValueOrDefault(name)));
    }

    public static async Task<Answer> LinkAsync(
        this Browser browser, TestBankServer bank, string id = "jasmine", string account = OpenAccount, string agree = Agree) =>
        await browser.ComeBackAsync(await browser.AgreeAtBankAsync(bank, id, account, agree));

    /// <summary>The accounts on the person's screen, such as "Jasmine Test Bank 1234".</summary>
    public static async Task<string[]> AccountsAsync(this Browser browser)
    {
        var accounts = await browser.GetAsync("/linked-accounts");
        Assert.Equal(HttpStatusCode.OK, accounts.Status);
        return [.. from account in accounts.Body.EnumerateArray() select $"{account.GetProperty("bank").GetString()} {account.GetProperty("ending").GetString()}"];
    }

    /// <summary>The same with everything that the app gets about each, the oldest first.</summary>
    public static async Task<ShownAccount[]> ShownAccountsAsync(this Browser browser)
    {
        var accounts = await browser.GetAsync("/linked-accounts");
        Assert.Equal(HttpStatusCode.OK, accounts.Status);
        return
        [
            .. from account in accounts.Body.EnumerateArray()
               select new ShownAccount(
                   account.GetProperty("id").GetString()!, account.GetProperty("bank").GetString()!, account.GetProperty("ending").GetString()!,
                   account.GetProperty("receives").GetBoolean(), account.GetProperty("canReceive").GetBoolean(),
                   account.TryGetProperty("isChosen", out var chosen) ? chosen.GetBoolean() : account.GetProperty("receives").GetBoolean(),
                   account.TryGetProperty("name", out var name) ? name.GetString() : null),
        ];
    }

    /// <summary>Opens and links a new account at each of these banks, and answers all that the person has then.</summary>
    public static async Task<ShownAccount[]> LinkAtAsync(this Browser browser, TestBankServer bank, params string[] ids)
    {
        foreach (var id in ids)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await browser.LinkAsync(bank, id)).Status);
        }

        return await browser.ShownAccountsAsync();
    }

    /// <summary>
    /// Links an account at another bank that belongs to somebody else with the same phone number, such as the wife of the one who
    /// linked the others.
    /// </summary>
    public static async Task<ShownAccount[]> LinkAsSomebodyElseAsync(this Browser browser, PayzoServer server, string number, string name, string bank = "cloud")
    {
        var chosen = await (await browser.GoToBankAsync(server.Bank, bank)).TapAsync(OpenAccount);
        await server.RenameAtTheBankAsync(number, name, bank);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.ComeBackAsync((await chosen.TapAsync(Agree)).Address)).Status);
        return await browser.ShownAccountsAsync();
    }

    /// <summary>The bank has another name for the person with this number from now on.</summary>
    public static async Task RenameAtTheBankAsync(this PayzoServer server, string number, string name, string bank) => Assert.Equal("1", await server.AskAsync(
        $"with changed as (update core.people set name = '{name}' where phone_number = '{number}' and bank = '{bank}' returning 1) select count(*) from changed", "test_bank_core"));

    /// <summary>The same bank, where everything works except ending a permission. Whoever wants to give one back hears an error.</summary>
    public static TestBankServer ThatEndsNothing(this TestBankServer bank) => bank.Another(
        services: services =>
        {
            foreach (var id in (string[])["jasmine", "cloud"])
            {
                services.AddKeyedScoped<ICoreSystem>(id, (provider, _) => new EndsNothing(ActivatorUtilities.CreateInstance<PretendCoreSystem>(provider, id)));
            }
        },
        settings: bank.ItsName);

    /// <summary>For the server that should reach this copy of the bank.</summary>
    public static (string Name, string Value) Setting(this TestBankServer bank) => ("Banks:Gateways:0:ServerAddress", bank.Address.AbsoluteUri);

    private sealed class EndsNothing(ICoreSystem right) : OtherCoreSystem(right)
    {
        public override Task EndLinkAsync(string link, CancellationToken cancellationToken) => throw new TimeoutException("The core system doesn't answer.");
    }

    /// <summary>Approves with the PIN that money arrives in this account from now on.</summary>
    public static Task<Answer> ReceiveAtAsync(this Browser browser, string account, string pin = Browser.Pin) =>
        browser.SendAsync(HttpMethod.Put, "/receiving-account", new { account, pin });

    /// <summary>Approves with the PIN that an account goes, and where money arrives instead.</summary>
    public static Task<Answer> RemoveAsync(this Browser browser, string account, string? receiveAt = null, string pin = Browser.Pin) =>
        browser.PostAsync("/account-removals", new { account, receiveAt, pin });

    /// <summary>How many permissions for Payzo the bank has in its books, for the person with this number.</summary>
    public static Task<string> LinksAtTheBankAsync(this PayzoServer server, string number) => server.AskAsync(
        $"select count(*) from core.links join core.accounts on number = account_number join core.people on people.id = person_id where phone_number = '{number}'",
        "test_bank_core");
}
