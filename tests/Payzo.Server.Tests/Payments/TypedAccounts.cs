using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Database;
using Payzo.Server.Modules.Payments;
using Payzo.Server.Security;
using Payzo.Server.Tests.Notifications;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Payments to an account number that somebody has typed. This release makes none. The next ones do (#38), and while they go out, this one still runs
/// beside them and takes care of whatever they have saved. So these tests write such a payment into the database as it will stand there, with a seal
/// that they work out by themselves.
/// </summary>
internal static class TypedAccounts
{
    /// <summary>The hash of an account that nobody else in the tests has typed.</summary>
    public static string NewLookup() => $"{Guid.NewGuid():N}{Guid.NewGuid():N}".ToUpper(CultureInfo.InvariantCulture);

    /// <summary>Makes a payment one to a typed account number. The account stays the same, and so does the money.</summary>
    /// <param name="owner">Whose account it is, if that is a customer. Otherwise nobody on Payzo gets the money.</param>
    /// <param name="lookup">Stands for the account. Two payments of somebody to one account have the same.</param>
    /// <param name="isNamed">
    /// Whether the bank has told the name. Otherwise the end of the number stands in its place, because everybody who reads a record wants to say something.
    /// </param>
    public static Task<string> TypeAccountAsync(this Stage stage, Guid payment, Guid? owner = null, string? lookup = null, bool isNamed = true) =>
        TypeAccountAsync(stage.Services, stage.AskAsync, payment, owner, lookup, isNamed);

    /// <inheritdoc cref="TypeAccountAsync(Stage, Guid, Guid?, string?, bool)" />
    public static Task<string> TypeAccountAsync(this WorkerStage stage, Guid payment, Guid? owner = null, bool isNamed = true) =>
        TypeAccountAsync(stage.Server.Services, stage.AskAsync, payment, owner, lookup: null, isNamed);

    private static async Task<string> TypeAccountAsync(IServiceProvider services, Func<string, Task<string>> ask, Guid payment, Guid? owner, string? lookup, bool isNamed)
    {
        lookup ??= NewLookup();
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await ask($"select customer_id from payments.payments where id = '{payment}'")));
        var (database, seals, hash) = (
            scope.ServiceProvider.GetRequiredService<PaymentsDbContext>(), scope.ServiceProvider.GetRequiredService<Seals>(), scope.ServiceProvider.GetRequiredService<KeyedHash>());
        await using var transaction = await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.True(seals.TryOpen(await database.Payments.AsNoTracking().SingleAsync(one => one.Id == payment, TestContext.Current.CancellationToken), out var open));
        Assert.True(seals.TryOpen(await database.Records.AsNoTracking().SingleAsync(one => one.PaymentId == payment, TestContext.Current.CancellationToken), out var record));

        var values = SealVersions.Now.Payments.Versions[1](open);
        Assert.Equal($"{open.Row.RecipientId}", $"{values[2]}");
        Assert.Equal(open.Row.NameIsChecked, values[^1]);
        (values[2], values[^1]) = (owner, isNamed);
        var ending = open.To.Number[^4..];
        record = record with { Person = isNamed ? record.Person : $"•••• {ending}" };
        await ask(
            $"""
            update payments.payments set recipient_id = {TextOf(owner)}, to_account_lookup = '{lookup}', name_is_checked = {isNamed}, seal = '{SealOf("payment", [.. values, lookup])}'
            where id = '{payment}';
            update payments.records set to_bank = '{open.To.Bank}', to_account_ending = '{Encrypt(ending, "to_account_ending")}', person = '{Encrypt(record.Person, "person")}',
              name_is_checked = {isNamed}, seal = '{SealOf("record", [.. SealVersions.Now.Records.Versions[0](record), null, open.To.Bank, ending, isNamed], version: 2)}'
            where payment_id = '{payment}'
            """);
        return lookup;

        string Encrypt(string text, string column) => seals.Encrypt(text, "records", column, record.Row.Id, record.Row.CustomerId).Value;

        string SealOf(string kind, object?[] all, int version = 3) => $"{version}.{hash.Of($"{kind}-seal/{version}", JsonSerializer.Serialize(all))}";
    }

    /// <summary>The same with what somebody has prepared and not approved yet. An intent never says whether the owner is a customer.</summary>
    public static async Task TypeAccountInIntentAsync(this Stage stage, Guid intent, string lookup)
    {
        await using var scope = stage.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(Guid.Parse(await stage.AskAsync($"select customer_id from payments.intents where id = '{intent}'")));
        var (database, seals, hash) = (
            scope.ServiceProvider.GetRequiredService<PaymentsDbContext>(), scope.ServiceProvider.GetRequiredService<Seals>(), scope.ServiceProvider.GetRequiredService<KeyedHash>());
        await using var transaction = await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.True(seals.TryOpen(await database.Intents.AsNoTracking().SingleAsync(one => one.Id == intent, TestContext.Current.CancellationToken), out var open));
        var values = SealVersions.Now.Intents.Versions[1](open);
        Assert.Equal($"{open.Row.RecipientId}", $"{values[5]}");
        values[5] = null;
        await stage.AskAsync(
            $"""
            update payments.intents set recipient_id = null, to_account_lookup = '{lookup}', seal = '3.{hash.Of("intent-seal/3", JsonSerializer.Serialize((object?[])[.. values, lookup]))}'
            where id = '{intent}'
            """);
    }

    /// <summary>Writes into the record of whoever got the money who has paid it, as the release after this one does, for their Payzo name.</summary>
    public static async Task SayWhoPaidAsync(this Stage stage, Guid payment, Person recipient)
    {
        var (payer, owner) = (Guid.Parse(await stage.ReadAsync(payment, "customer_id")), await stage.IdOfAsync(recipient));
        await using var scope = stage.Services.GetRequiredService<IServiceScopeFactory>().CreateScopeFor(owner);
        var (database, seals, hash) = (
            scope.ServiceProvider.GetRequiredService<PaymentsDbContext>(), scope.ServiceProvider.GetRequiredService<Seals>(), scope.ServiceProvider.GetRequiredService<KeyedHash>());
        await using var transaction = await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.True(seals.TryOpen(await database.Records.AsNoTracking().SingleAsync(one => one.PaymentId == payment, TestContext.Current.CancellationToken), out var record));
        object?[] values = [.. SealVersions.Now.Records.Versions[0](record), payer, null, null, true];
        await stage.AskAsync(
            $"update payments.records set payer_id = '{payer}', seal = '2.{hash.Of("record-seal/2", JsonSerializer.Serialize(values))}' where id = '{record.Row.Id}'");
    }

    private static string TextOf(Guid? id) => id is null ? "null" : $"'{id}'";
}
