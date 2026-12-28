using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>My own QR code, and whom somebody else's leads to.</summary>
public sealed class QrCodeTests(PayzoServer server)
{
    [Fact]
    public async Task Everybody_has_one_code_which_stays_the_same_on_every_phone_and_copy_of_the_server()
    {
        await using var otherCopy = server.Start();
        var person = await server.NewPersonAsync();

        var code = await person.Browser.QrCodeAsync();

        Assert.Matches(QrCodes.Text, code);
        Assert.Equal(QrCodes.WithGoodChecksum(code), code);
        Assert.Equal(code, await person.Browser.QrCodeAsync());
        Assert.Equal(code, await person.Browser.Copy(otherCopy.Http).QrCodeAsync());
        Assert.NotEqual(code, await (await server.NewPersonAsync()).Browser.QrCodeAsync());
        Assert.Equal("1", await server.AskAsync($"select count(*) from payments.qr_codes where customer_id = '{await server.IdOfAsync(person.Phone)}'"));
    }

    /// <summary>The first time, two phones ask at the same moment, on two copies of the server, and neither finds a code.</summary>
    [Fact]
    public async Task Two_phones_that_ask_for_the_first_time_at_the_same_moment_get_the_same_code()
    {
        const string name = "payzo_two_phones";
        var database = await server.NewDatabaseAsync(name);
        await using var copy = server.Start(settings: database);
        await using var otherCopy = server.Start(settings: database);
        var person = await server.NewPersonAsync(copy: copy.Http);
        await using var connection = new NpgsqlConnection(server.ConnectionOfOwner(name));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var before = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        // Both can still look, and wait with what they want to add.
        await using (var hold = new NpgsqlCommand("lock table payments.qr_codes in share row exclusive mode", connection, before))
        {
            await hold.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var both = Task.WhenAll(person.Browser.QrCodeAsync(), person.Browser.Copy(otherCopy.Http).QrCodeAsync());
        while (await server.AskAsync("select count(*) from pg_locks where relation = 'payments.qr_codes'::regclass and not granted", name) != "2")
        {
            Assert.False(both.IsCompleted, "Nobody has waited.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await before.CommitAsync(TestContext.Current.CancellationToken);

        Assert.Single((await both).Distinct());
        Assert.Equal("1", await server.AskAsync("select count(*) from payments.qr_codes", name));
    }

    [Fact]
    public async Task My_code_comes_with_the_name_that_a_payer_sees_and_says_nothing_about_me()
    {
        var person = await server.NewPersonAsync();

        var answer = await person.Browser.PostAsync("/qr-code");

        Assert.Equal("name text", string.Join(' ', answer.Body.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal)));
        Assert.Equal(person.Name, answer.Body.GetProperty("name").GetString());
        var code = answer.Body.GetProperty("text").GetString()!;
        var id = Base64Url.DecodeFromChars(QrCodes.Text.Match(code).Groups[1].Value);
        Assert.Equal(16, id.Length); // 128 random bits
        var customer = await server.IdOfAsync(person.Phone);
        foreach (var known in (Guid[])[customer, person.Account])
        {
            Assert.NotEqual(known, new Guid(id, bigEndian: true));
            Assert.NotEqual(known, new Guid(id));
        }

        foreach (var known in (string[])[person.Phone[4..], person.AccountNumber, person.Name.Split(' ')[0]])
        {
            Assert.DoesNotContain(known, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Whoever_scans_a_code_sees_the_full_name_and_can_pay()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();

        var found = await payer.Browser.ScanAsync(code);
        Assert.Equal((HttpStatusCode.OK, recipient.Name), (found.Status, found.Body.GetProperty("name").GetString()));
        // The name, and nothing about an account, a bank or who this is in our tables.
        Assert.Equal("name", string.Join(' ', found.Body.EnumerateObject().Select(field => field.Name)));

        var intent = await payer.PrepareWithCodeAsync(code, 12_500);
        Assert.Equal((HttpStatusCode.Created, recipient.Name), (intent.Status, intent.Body.GetProperty("recipient").GetString()));
        var payment = await payer.ApproveAsync(intent.Body.GetProperty("id").GetGuid());
        var id = payment.Body.GetProperty("id").GetGuid();
        await payer.UntilAsync(id, "completed");
        Assert.Equal(payer.Name, (await recipient.UntilAsync(id, "completed")).Body.GetProperty("person").GetString());
    }

    /// <summary>A person who gets money at another bank, under another name, keeps their code.</summary>
    [Fact]
    public async Task A_code_leads_to_where_money_arrives_now()
    {
        var payer = await server.NewPersonAsync();
        var recipient = new Browser(server.Http);
        var number = await recipient.SignUpWithNewNumberAsync();
        await recipient.LinkAtAsync(server.Bank, "jasmine", "jasmine");
        var code = await recipient.QrCodeAsync();
        const string hers = "سلمى البيت الثاني"; // the test bank gives nobody this name
        var accounts = await recipient.LinkAsSomebodyElseAsync(server, number, hers);

        Assert.Equal(HttpStatusCode.NoContent, (await recipient.ReceiveAtAsync(accounts[2].Id)).Status);

        Assert.Equal(hers, (await payer.Browser.ScanAsync(code)).Body.GetProperty("name").GetString());
        var mine = await recipient.PostAsync("/qr-code");
        Assert.Equal((code, hers), (mine.Body.GetProperty("text").GetString(), mine.Body.GetProperty("name").GetString()));
    }

    /// <summary>One wrong sign, wherever it is, never leads to anybody. Without the checksum it could lead to somebody else.</summary>
    [Fact]
    public async Task A_code_with_any_sign_changed_or_lost_is_refused()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();
        var damaged = Enumerable.Range(0, code.Length).SelectMany(i => (string[])
            [
                $"{code[..i]}{(char.IsAsciiDigit(code[i]) ? (char)('0' + ((code[i] - '0' + 1) % 10)) : code[i] == 'a' ? 'b' : 'a')}{code[(i + 1)..]}",
                code.Remove(i, 1),
            ]).ToArray();

        var problems = new ConcurrentBag<string?>();
        await Parallel.ForEachAsync(damaged, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (text, _) =>
        {
            var answer = await payer.Browser.Copy().ScanAsync(text);
            Assert.True(answer.Problem is "damaged-code" or "not-a-payzo-code", $"{text}: {answer.Text}");
            problems.Add(answer.Problem);
        });

        Assert.Contains("damaged-code", problems);
        Assert.Equal(HttpStatusCode.OK, (await payer.Browser.ScanAsync(code)).Status); // and none of them has cost anything
    }

    /// <summary>
    /// The checksum has no key, so anybody can make a good one. What stands in a code beside the id is only ever what Payzo writes: an app
    /// that doesn't know what something means must not pay as if it weren't there.
    /// </summary>
    [Fact]
    public async Task An_edited_code_with_a_good_checksum_is_refused_too()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();

        foreach (var (before, after) in ((string, string)[])
            [
                ("5905Payzo", "5905Pazyo"), // another name
                ("5905Payzo", "5914Sara Al-Khatib"),
                ("5303760", "5303840"), // dollars
                ("5802SY", "54041.505802SY"), // an amount
                ("010211", "010212"), // for one payment only
                ("5802SY", "5802SY5802SY"), // the same thing twice
                ("6002SY", "6002SY6100"), // something without a value
                ("6002SY", "6002SY9104abcd"), // something of somebody else's
                ("000201010211", "010211000201"), // another order
                ("2662", "2762"), // another place
            ])
        {
            Assert.Contains(before, code, StringComparison.Ordinal);
            var answer = await payer.Browser.ScanAsync(QrCodes.WithGoodChecksum(code.Replace(before, after, StringComparison.Ordinal)));
            Assert.Equal((after, HttpStatusCode.BadRequest, "damaged-code"), (after, answer.Status, answer.Problem));
        }
    }

    [Fact]
    public async Task A_code_of_somebody_else_than_Payzo_is_refused()
    {
        var payer = await server.NewPersonAsync();

        foreach (var code in (string[])
            [
                "https://payzo.example/pay",
                "WIFI:T:WPA;S:Home;P:secret;;",
                "0002",
                "سلمى \uD83D\uDE00",
                // EMVCo's own example: a good code, of another payment service.
                "00020101021229300012D156000000000510A93FO3230Q31280012D15600000001030812345678520441115802CN5914BEST TRANSPORT6007BEIJING64200002ZH0104最佳运输0202北京540523.7253031565502016233030412340603***0708A60086670902ME91320016A0112233449988770708123456786304A13A",
            ])
        {
            foreach (var answer in (Answer[])[await payer.Browser.ScanAsync(code), await payer.PrepareWithCodeAsync(code, 100)])
            {
                Assert.Equal((code, HttpStatusCode.BadRequest, "not-a-payzo-code"), (code, answer.Status, answer.Problem));
            }
        }
    }

    [Fact]
    public async Task A_text_longer_than_any_payment_code_is_not_read_at_all()
    {
        var payer = await server.NewPersonAsync();
        var code = await (await server.NewPersonAsync()).Browser.QrCodeAsync();

        Assert.Equal("not-a-payzo-code", (await payer.Browser.ScanAsync(new('0', 512))).Problem);
        foreach (var text in (string[])[new('0', 513), code + new string('0', 400), ""])
        {
            var answer = await payer.Browser.ScanAsync(text);
            Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
            Assert.DoesNotContain("0000000000", answer.Text, StringComparison.Ordinal); // it isn't sent back either
        }
    }

    [Fact]
    public async Task An_unknown_code_and_one_that_was_replaced_are_the_same_to_whoever_scans_them()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var old = await recipient.Browser.QrCodeAsync();
        var id = QrCodes.Text.Match(old).Groups[1].Value;
        var unknown = QrCodes.WithGoodChecksum(old.Replace(id, Base64Url.EncodeToString(Guid.NewGuid().ToByteArray()), StringComparison.Ordinal));
        await server.AskAsync($"delete from payments.qr_codes where customer_id = '{await server.IdOfAsync(recipient.Phone)}'");
        var now = await recipient.Browser.QrCodeAsync();

        Assert.NotEqual(old, now);
        foreach (var code in (string[])[old, unknown])
        {
            foreach (var answer in (Answer[])[await payer.Browser.ScanAsync(code), await payer.PrepareWithCodeAsync(code, 100)])
            {
                Assert.Equal((HttpStatusCode.NotFound, "unknown-code"), (answer.Status, answer.Problem));
            }
        }

        Assert.Equal(HttpStatusCode.OK, (await payer.Browser.ScanAsync(now)).Status);
    }

    /// <summary>Otherwise whoever can write to the database could get the money that people pay at somebody else's code.</summary>
    [Fact]
    public async Task A_code_that_somebody_has_moved_in_the_database_leads_to_nobody()
    {
        var (payer, victim, thief) = (await server.NewPersonAsync(), await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await victim.Browser.QrCodeAsync();
        await server.AskAsync($"update payments.qr_codes set customer_id = '{await server.IdOfAsync(thief.Phone)}' where customer_id = '{await server.IdOfAsync(victim.Phone)}'");

        Assert.Equal("unknown-code", (await payer.Browser.ScanAsync(code)).Problem);

        // And the thief's app doesn't show it as theirs.
        var theirs = await thief.Browser.QrCodeAsync();
        Assert.NotEqual(code, theirs);
        Assert.Equal(thief.Name, (await payer.Browser.ScanAsync(theirs)).Body.GetProperty("name").GetString());
    }

    [Fact]
    public async Task My_own_code_is_refused()
    {
        var person = await server.NewPersonAsync();
        var code = await person.Browser.QrCodeAsync();

        foreach (var answer in (Answer[])[await person.Browser.ScanAsync(code), await person.PrepareWithCodeAsync(code, 100)])
        {
            Assert.Equal((HttpStatusCode.BadRequest, "own-code"), (answer.Status, answer.Problem));
        }
    }

    [Fact]
    public async Task Somebody_who_cannot_get_money_now_reads_so_before_they_show_their_code_and_so_does_the_payer()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();
        await recipient.Browser.LinkAtAsync(server.Bank, "cloud"); // nobody has chosen this one
        await server.AskAsync($"update banks.linked_accounts set bank = 'gone' where id = '{recipient.Account}'");

        foreach (var answer in (Answer[])[await payer.Browser.ScanAsync(code), await payer.PrepareWithCodeAsync(code, 100)])
        {
            Assert.Equal((HttpStatusCode.Conflict, "cannot-receive"), (answer.Status, answer.Problem));
        }

        var mine = await recipient.Browser.PostAsync("/qr-code");
        Assert.Equal((HttpStatusCode.Conflict, "no-receiving-account"), (mine.Status, mine.Problem));
    }

    [Fact]
    public async Task Without_a_linked_bank_there_is_no_code_and_nobody_is_looked_up()
    {
        var code = await (await server.NewPersonAsync()).Browser.QrCodeAsync();
        var curious = new Browser(server.Http);
        await curious.SignUpWithNewNumberAsync();

        foreach (var answer in (Answer[])[await curious.PostAsync("/qr-code"), await curious.ScanAsync(code)])
        {
            Assert.Equal((HttpStatusCode.Conflict, "no-linked-account"), (answer.Status, answer.Problem));
        }
    }

    [Fact]
    public async Task A_payment_says_in_one_way_whom_it_is_for()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();

        var both = await payer.Browser.PostWithKeyAsync("/payment-intents", new { fromAccountId = payer.Account, code, phone = recipient.Phone, amount = 100 });
        var all = await payer.Browser.PostWithKeyAsync("/payment-intents", new { fromAccountId = payer.Account, code, phone = recipient.Phone, samePersonAs = Guid.NewGuid(), amount = 100 });

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (both.Status, all.Status));
    }

    /// <summary>
    /// Nobody can guess an id, so scanning doesn't use up the twenty people whose numbers somebody can look up in a day. It has a limit of
    /// its own, so that nobody tries for long.
    /// </summary>
    [Fact]
    public async Task Scanning_has_a_limit_of_its_own_and_costs_no_new_people()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow); // it stands still, so all of this is on one day
        await using var copy = server.Start(clock, ("Payments:MostNewCodesADay", "4"));
        await using var otherCopy = server.Start(clock, ("Payments:MostNewCodesADay", "4"));
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();
        var id = QrCodes.Text.Match(code).Groups[1].Value;
        var (here, there) = (payer.Browser.Copy(copy.Http), payer.Browser.Copy(otherCopy.Http));

        var first = await here.ScanAsync(code);
        Assert.Equal("\"new-codes\";q=4;w=86400", first.Headers.GetValues("RateLimit-Policy").Single());
        Assert.StartsWith("\"new-codes\";r=3;", first.Headers.GetValues("RateLimit").Single(), StringComparison.Ordinal);
        // The same one again costs nothing, and neither does what was never a code of Payzo.
        Assert.StartsWith("\"new-codes\";r=3;", (await there.ScanAsync(code)).Headers.GetValues("RateLimit").Single(), StringComparison.Ordinal);
        Assert.Equal("not-a-payzo-code", (await here.ScanAsync("https://payzo.example")).Problem);

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => payer.Browser.Copy(i % 2 == 0 ? copy.Http : otherCopy.Http).ScanAsync(
            QrCodes.WithGoodChecksum(code.Replace(id, Base64Url.EncodeToString(Guid.NewGuid().ToByteArray()), StringComparison.Ordinal)))));
        Assert.Equal(3, answers.Count(answer => answer.Problem == "unknown-code"));
        Assert.All(answers.Where(answer => answer.Problem != "unknown-code"), answer =>
        {
            Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-qr-codes"), (answer.Status, answer.Problem));
            Assert.InRange(int.Parse(answer.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, 86_400);
        });

        Assert.Equal(HttpStatusCode.OK, (await here.ScanAsync(code)).Status); // whoever was scanned today is still there
        var typed = await here.PostAsync("/recipients/search", new { phone = recipient.Phone });
        Assert.StartsWith("\"new-people\";r=19;", typed.Headers.GetValues("RateLimit").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asking_for_my_own_code_has_a_limit_too()
    {
        await using var copy = server.Start(new FakeTimeProvider(DateTimeOffset.UtcNow), ("Payments:MostOwnCodesAnHour", "2"));
        var browser = (await server.NewPersonAsync()).Browser.Copy(copy.Http);

        Assert.Equal(await browser.QrCodeAsync(), await browser.QrCodeAsync());

        var third = await browser.PostAsync("/qr-code");
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-qr-codes"), (third.Status, third.Problem));
        Assert.InRange(int.Parse(third.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture), 1, 3_600);
    }

    /// <summary>The text is somebody else's, and whoever has it can pay the person: it belongs into no log and into no counter.</summary>
    [Fact]
    public async Task What_was_scanned_stands_in_no_log_and_not_in_Redis()
    {
        var log = new LogLines();
        await using var copy = server.StartWith(services => services.AddSingleton<ILoggerProvider>(log), settings: ("Logging:LogLevel:Default", "Trace"));
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        var code = await recipient.Browser.QrCodeAsync();
        var (text, id) = (QrCodes.Text.Match(code).Groups[1].Value, new Guid(Base64Url.DecodeFromChars(QrCodes.Text.Match(code).Groups[1].Value), bigEndian: true));
        payer = payer with { Browser = payer.Browser.Copy(copy.Http) };

        await recipient.Browser.Copy(copy.Http).QrCodeAsync();
        Assert.Equal(HttpStatusCode.OK, (await payer.Browser.ScanAsync(code)).Status);
        Assert.Equal(HttpStatusCode.Created, (await payer.PrepareWithCodeAsync(code, 100)).Status);
        Assert.Equal("damaged-code", (await payer.Browser.ScanAsync(code[..^1] + "x")).Problem);
        Assert.Equal("not-a-payzo-code", (await payer.Browser.ScanAsync("WIFI:T:WPA;S:Home;P:my-secret;;")).Problem);

        Assert.Contains(log.All, line => line.Contains("payments.qr_codes", StringComparison.Ordinal)); // it does hear what the database is asked
        foreach (var secret in (string[])[text, $"{id}", "my-secret"])
        {
            Assert.DoesNotContain(log.All, line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }

        var kept = await server.ReadAllOfRedisAsync();
        Assert.Contains(kept, line => line.Contains("new-codes:", StringComparison.Ordinal));
        Assert.DoesNotContain(kept, line => line.Contains(text, StringComparison.Ordinal) || line.Contains($"{id}", StringComparison.OrdinalIgnoreCase));
    }
}
