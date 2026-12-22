using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Security;

namespace Payzo.Server.Tests.Accounts;

/// <summary>What somebody learns, or can do, who gets hold of the database but not of the server's keys.</summary>
public sealed class EncryptionTests(PayzoServer server)
{
    private readonly Browser _browser = new(server.Http);

    [Fact]
    public async Task A_stolen_database_gives_away_neither_numbers_nor_PINs()
    {
        var number = await _browser.SignUpWithNewNumberAsync();

        // Everything that is kept about this person, byte for byte.
        var stolen = new List<byte[]>();
        foreach (var (table, column) in ((string, string)[])[("customers", "id"), ("sessions", "customer_id"), ("session_tokens", "customer_id")])
        {
            using var row = JsonDocument.Parse(await AskAsync($"select to_jsonb(t) from accounts.{table} t where {column} = '{IdOf(_browser)}'"));
            stolen.AddRange(row.RootElement.EnumerateObject().Select(value => BytesOf(value.Value.ToString())));
        }

        foreach (var form in (string[])[number, number[1..], number[4..], Browser.Pin, "$argon2id$", _browser.Cookies[Browser.SessionCookie].Split('.')[2]])
        {
            var bytes = Encoding.UTF8.GetBytes(form);
            Assert.DoesNotContain(stolen, kept => kept.AsSpan().IndexOf(bytes) >= 0);
            // A hash without a key is no protection for a number: there are only some million to try.
            if (form.Length < 20)
            {
                Assert.DoesNotContain(stolen, kept => kept.AsSpan().IndexOf(SHA256.HashData(bytes)) >= 0);
            }
        }

        // PostgreSQL writes binary values as \x and hexadecimal digits.
        static byte[] BytesOf(string value) =>
            value.StartsWith("\\x", StringComparison.Ordinal) ? Convert.FromHexString(value.AsSpan(2)) : Encoding.UTF8.GetBytes(value);
    }

    [Theory]
    [InlineData("phone")]
    [InlineData("pin_hash")]
    public async Task A_value_that_was_moved_to_another_row_is_noticed(string column)
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        var attacker = new Browser(server.Http);
        var attackersNumber = Browser.NewNumber();
        await attacker.ProveAsync(attackersNumber);
        await attacker.SignUpAsync("730264");

        // An attacker who can write to the database, but has no keys, gives somebody else their own value.
        await AskAsync(
            $"""
            update accounts.customers set {column} = (select {column} from accounts.customers where id = '{IdOf(attacker)}')
            where id = '{IdOf(_browser)}' returning 1
            """);

        var otherPhone = new Browser(server.Http);
        await otherPhone.ProveAsync(number);
        var answer = column == "phone" ? await _browser.GetAsync("/me") : await otherPhone.SignInAsync("730264");
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.Null(otherPhone.AccessToken);
    }

    [Fact]
    public async Task Keys_can_be_changed_while_older_data_stays_readable()
    {
        var number = await _browser.SignUpWithNewNumberAsync();
        (string, string)[] newKeys =
        [
            .. from key in (string[])["PersonalData", "Pins", "AccessTokens"]
            from setting in ((string, string)[])[($"Keys:{key}:Current", "2"), ($"Keys:{key}:Versions:2", NewKey())]
            select setting,
        ];
        await using var copy = server.Start(settings: newKeys);

        // A token that was signed with the old key, and an account from before.
        Assert.Equal(HttpStatusCode.OK, (await new Browser(copy.Http) { AccessToken = _browser.AccessToken }.GetAsync("/me")).Status);
        var otherPhone = new Browser(copy.Http);
        await otherPhone.ProveAsync(number);
        Assert.Equal(HttpStatusCode.OK, (await otherPhone.SignInAsync()).Status);

        // New data uses the new keys, and a server that has only the old ones can't read it.
        var newPerson = new Browser(copy.Http);
        await newPerson.SignUpWithNewNumberAsync();
        Assert.Equal(HttpStatusCode.OK, (await newPerson.GetAsync("/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await new Browser(server.Http) { AccessToken = newPerson.AccessToken }.GetAsync("/me")).Status);
        Assert.Equal("0202", await AskAsync(
            $"select encode(substr(phone, 1, 1) || substr(pin_hash, 1, 1), 'hex') from accounts.customers where id = '{IdOf(newPerson)}'"));
    }

    /// <summary>Names arrive with the banks. Their column is ready, and takes nothing but encrypted text.</summary>
    [Fact]
    public async Task A_name_is_encrypted_too()
    {
        await using var scope = server.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
        var encryption = scope.ServiceProvider.GetRequiredService<PersonalDataEncryption>();
        var id = Guid.CreateVersion7();
        scope.ServiceProvider.GetRequiredService<CurrentCustomer>().Set(id);
        const string name = "ليلى حداد";

        await using (var transaction = await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            database.Add(new Customer
            {
                Id = id,
                Name = encryption.Encrypt(name, Customer.NamePlace(id)),
                Phone = encryption.Encrypt("+963944000000", Customer.PhonePlace(id)),
                PhoneLookup = RandomNumberGenerator.GetBytes(32),
                PinHash = new([]),
                AdultConfirmedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
        }

        database.ChangeTracker.Clear();
        await using (await database.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            var customer = await database.Customers.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Equal(name, encryption.Decrypt(customer.Name!.Value, Customer.NamePlace(id)));
            Assert.Throws<AuthenticationTagMismatchException>(() => encryption.Decrypt(customer.Name!.Value, Customer.PhonePlace(id)));
        }

        var kept = await AskAsync($"select encode(name, 'hex') from accounts.customers where id = '{id}'");
        Assert.DoesNotContain(Convert.ToHexStringLower(Encoding.UTF8.GetBytes(name)), kept, StringComparison.Ordinal);
    }

    private static Guid IdOf(Browser browser) => Guid.Parse(browser.Cookies[Browser.SessionCookie].Split('.')[0]);

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Asks the database one question, as somebody who may see everything.</summary>
    private async Task<string> AskAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(server.OwnerOfEverything);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return $"{await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)}";
    }
}
