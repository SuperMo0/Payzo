using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BankMessages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Payments;

namespace Payzo.Server.Tests.Banks;

/// <summary>
/// The door at which banks bring messages. Nobody signs in there, so anybody can knock: what counts is the signature of the bank whose door it is
/// (ADR 0004). Every message here is about a payment that Payzo doesn't know. What a message does to a payment is in <see cref="BankNewsTests"/>.
/// </summary>
public sealed class BankDoorTests(PayzoServer server)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    /// <summary>Whatever isn't the word of this bank to Payzo, said just now, is refused, and leaves nothing behind.</summary>
    [Theory]
    [InlineData("good", HttpStatusCode.NoContent, null)]
    [InlineData("signed by somebody else", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("with a key that nobody knows", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("without a signature", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("from another sender", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("for another partner", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("an answer", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("a balance", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("another kind of token", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("without a number", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("with a number that is too long", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("nonsense", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("with a strange header", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("nothing", HttpStatusCode.BadRequest, "not-from-this-bank")]
    [InlineData("from ten minutes ago", HttpStatusCode.BadRequest, "wrong-time")]
    [InlineData("from the future", HttpStatusCode.BadRequest, "wrong-time")]
    [InlineData("that counts for a day", HttpStatusCode.BadRequest, "wrong-time")]
    public async Task Only_what_this_bank_has_just_signed_for_Payzo_gets_in(string message, HttpStatusCode status, string? problem)
    {
        await using var stage = Stage.Build(server);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var (bank, now) = (server.Bank.Address.AbsoluteUri, stage.Clock.GetUtcNow());
        var good = stage.Sign(server, BankNews.MoneyMoved, About());
        var jwt = message switch
        {
            "good" => good,
            "signed by somebody else" => BankNews.Sign(stranger, bank, now, BankNews.MoneyMoved, About(), change: (header, _) => header["kid"] = MessageKeys.Of(stage.Messenger.BankKey).KeyId),
            "with a key that nobody knows" => BankNews.Sign(stranger, bank, now, BankNews.MoneyMoved, About()),
            "without a signature" => $"{good[..good.LastIndexOf('.')]}.",
            "from another sender" => With((_, claims) => claims["iss"] = "https://another-bank.example/"),
            "for another partner" => With((_, claims) => claims["aud"] = "another-partner"),
            "an answer" => With((_, claims) => claims["in_reply_to"] = "a-question"),
            "a balance" => With((header, _) => header["typ"] = "camt.052.001.08+jwt"),
            "another kind of token" => With((header, _) => header["typ"] = "JWT"),
            "without a number" => With((_, claims) => claims.Remove("jti")),
            "with a number that is too long" => With((_, claims) => claims["jti"] = new string('1', 65)),
            "nonsense" => "a.b.c",
            "with a strange header" => With((header, _) => (header["kid"], header["typ"]) = (5, 7)),
            "nothing" => "",
            "from ten minutes ago" => With((_, claims) => Move(claims, -10)),
            "from the future" => With((_, claims) => Move(claims, 1)),
            _ => With((_, claims) => claims["exp"] = now.AddDays(1).ToUnixTimeSeconds()),
        };

        var said = await stage.Http.TellAsync(jwt);

        Assert.Equal((status, problem), (said.Status, said.Problem));
        Assert.DoesNotContain("Microsoft", said.Said, StringComparison.Ordinal); // nothing about how it was checked
        if (jwt.Length > 10 && message is not "without a number")
        {
            Assert.Equal(message == "good" ? "UnknownPayment" : "nothing", await stage.KeptOfAsync(jwt));
        }

        string With(Action<Dictionary<string, object>, Dictionary<string, object>> change) => stage.Sign(server, BankNews.MoneyMoved, About(), change: change);

        static void Move(Dictionary<string, object> claims, int minutes)
        {
            foreach (var name in (string[])["iat", "exp"])
            {
                claims[name] = (long)claims[name] + (60 * minutes);
            }
        }
    }

    [Fact]
    public async Task A_bank_that_Payzo_does_not_know_has_no_door()
    {
        var said = await server.Http.TellAsync("a.b.c", "palm");

        Assert.Equal((HttpStatusCode.NotFound, "unknown-connection"), (said.Status, said.Problem));
    }

    /// <summary>
    /// The signature is right, and nobody can do anything with it. So the bank needn't send it again, and people can look at it. A DTD could make a
    /// reader open files and addresses, or grow without end.
    /// </summary>
    [Theory]
    [InlineData("no XML at all")]
    [InlineData("<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.054.001.08\"><Nonsense/></Document>")]
    [InlineData("<Document xmlns=\"urn:example:unknown\"/>")]
    [InlineData("<!DOCTYPE d [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.054.001.08\">&a;</Document>")]
    [InlineData("<!DOCTYPE d [<!ENTITY a \"aaaa\"><!ENTITY b \"&a;&a;&a;&a;\">]><Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.054.001.08\">&b;</Document>")]
    public async Task What_the_bank_has_signed_and_nobody_can_read_is_kept_and_reported(string text)
    {
        await using var stage = Stage.Build(server);
        var message = stage.Sign(server, BankNews.MoneyMoved, text);

        Assert.Equal(new(HttpStatusCode.NoContent, "", null), await stage.Http.TellAsync(message));

        Assert.Equal("Unreadable", await stage.KeptOfAsync(message));
    }

    [Fact]
    public async Task A_message_that_is_too_large_or_is_something_else_is_not_even_read()
    {
        await using var stage = Stage.Build(server);
        var large = stage.Sign(server, BankNews.MoneyMoved, new string('a', 64 * 1024));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await stage.Http.TellAsync(large)).Status);
        Assert.Equal("nothing", await stage.KeptOfAsync(large));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, About()), type: "application/json")).Status);
    }

    /// <summary>
    /// The bank has a new key, and takes the old one out because somebody has stolen it. The thief has a quarter of an hour at most, or an hour while
    /// the bank can't say which keys it has. After that Payzo doesn't guess: the bank hears that it should come again.
    /// </summary>
    [Fact]
    public async Task A_key_that_the_bank_has_taken_out_counts_for_a_quarter_of_an_hour_and_an_hour_at_most()
    {
        using var keys = new KeysOfBank();
        await using var signpost = await keys.StartAsync(server.Bank);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var payzo = server.Start(clock, signpost.Setting, server.RedisOfItsOwn);
        var (old, next) = (keys.New(), keys.New());
        keys.Published = [old];
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(old)).Status);

        keys.Published = [next];
        clock.Advance(16 * Minute);
        Assert.Equal((HttpStatusCode.BadRequest, "not-from-this-bank"), await ProblemAsync(old));
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(next)).Status);

        keys.IsSilent = true;
        clock.Advance(58 * Minute);
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(next)).Status);
        clock.Advance(3 * Minute);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "try-again"), await ProblemAsync(next));
        Assert.NotNull((await TellAsync(next)).ComesAgainAfter);

        keys.IsSilent = false;
        clock.Advance(5 * Minute);
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(next)).Status);

        Task<Told> TellAsync(ECDsa key) => payzo.Http.TellAsync(BankNews.Sign(key, server.Bank.Address.AbsoluteUri, clock.GetUtcNow(), BankNews.MoneyMoved, About()));

        async Task<(HttpStatusCode, string?)> ProblemAsync(ECDsa key) => await TellAsync(key) is var said ? (said.Status, said.Problem) : default;
    }

    /// <summary>
    /// A stranger can write any name of a key into a message. Payzo then looks at the bank whether there is a new one, but not more often than every
    /// five minutes, however many strangers there are and also while the bank doesn't answer. After that, a new key is found all the same.
    /// </summary>
    [Fact]
    public async Task Strangers_cannot_make_Payzo_ask_the_bank_for_its_keys_all_the_time()
    {
        using var keys = new KeysOfBank();
        await using var signpost = await keys.StartAsync(server.Bank);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var payzo = server.Start(clock, signpost.Setting, server.RedisOfItsOwn);
        var (first, second) = (keys.New(), keys.New());
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        keys.IsSilent = true;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => TellAsync(stranger)));
        Assert.Equal(1, keys.Asked);

        (keys.IsSilent, keys.Published) = (false, [first]);
        clock.Advance(5 * Minute);
        var before = keys.Asked;
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => TellAsync(stranger)));
        Assert.Equal(before + 1, keys.Asked);

        keys.Published = [first, second];
        clock.Advance(2 * Minute);
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(first)).Status);
        var said = await TellAsync(second); // the bank isn't told that its signature is wrong, because nobody has looked
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "try-again", 3 * Minute), (said.Status, said.Problem, said.ComesAgainAfter));
        clock.Advance(3 * Minute);
        Assert.Equal(HttpStatusCode.NoContent, (await TellAsync(second)).Status);
        Assert.Equal(before + 2, keys.Asked);

        Task<Told> TellAsync(ECDsa key) => payzo.Http.TellAsync(BankNews.Sign(key, server.Bank.Address.AbsoluteUri, clock.GetUtcNow(), BankNews.MoneyMoved, About()));
    }

    /// <summary>
    /// While the bank doesn't say which keys it has, nobody can check anything. Strangers would otherwise have no limit just then. The bank itself
    /// hears when it makes sense to come again.
    /// </summary>
    [Fact]
    public async Task What_nobody_can_check_now_counts_for_whoever_brought_it()
    {
        using var keys = new KeysOfBank { IsSilent = true };
        await using var signpost = await keys.StartAsync(server.Bank);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var payzo = server.Start(clock, signpost.Setting, ("Banks:MostFalseMessagesAMinute", "3"), server.RedisOfItsOwn);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var heard = new List<(HttpStatusCode, TimeSpan?)>();
        for (var i = 0; i < 4; i++)
        {
            var said = await payzo.Http.TellAsync(BankNews.Sign(stranger, server.Bank.Address.AbsoluteUri, clock.GetUtcNow(), BankNews.MoneyMoved, About()), from: "203.0.113.8");
            heard.Add((said.Status, said.Status == HttpStatusCode.ServiceUnavailable ? said.ComesAgainAfter : null));
        }

        var later = (HttpStatusCode.ServiceUnavailable, (TimeSpan?)(5 * Minute));
        Assert.Equal([later, later, later, (HttpStatusCode.TooManyRequests, null)], heard);
    }

    /// <summary>
    /// The connection breaks while Payzo reads the message, again and again. That is nobody's mistake but that of whoever brought it. If each of them
    /// were an error of ours, strangers could fill the log, and would have no limit.
    /// </summary>
    [Fact]
    public async Task Whoever_hangs_up_in_the_middle_leaves_no_line_in_the_log_and_uses_up_a_try()
    {
        const string address = "203.0.113.9";
        await using var stage = Stage.Build(server, settings: [("Banks:MostFalseMessagesAMinute", "30"), server.RedisOfItsOwn]);

        // What the bank has signed uses up no try, so it only shows whether one is left.
        for (var i = 0; (await stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, About()), from: address)).Status != HttpStatusCode.TooManyRequests; i++)
        {
            Assert.True(i < 10, "Whoever hangs up can try as often as they want.");
            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => HangUpAsync())); // many at once, because it depends on the moment what Payzo sees of it
        }

        Assert.DoesNotContain(stage.Log.All, line => line.Contains("couldn't be taken", StringComparison.Ordinal));

        async Task HangUpAsync()
        {
            using var connection = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await connection.ConnectAsync(stage.Http.BaseAddress!.Host, stage.Http.BaseAddress.Port, Cancelled);
            await connection.SendAsync(
                Encoding.ASCII.GetBytes($"POST /api/v1/bank-messages/test-banks HTTP/1.1\r\nHost: localhost\r\nContent-Type: application/jwt\r\nX-Forwarded-For: {address}\r\nContent-Length: 5000\r\n\r\nabc"), Cancelled);
            await Task.Delay(50, Cancelled); // until Payzo waits for the rest
            connection.LingerState = new(enable: true, seconds: 0); // it isn't a goodbye, but a broken connection
        }
    }

    /// <summary>What isn't signed by the bank costs nothing but the check of that, also while something of ours doesn't work.</summary>
    [Fact]
    public async Task Strangers_leave_no_line_in_the_log_also_while_the_database_is_away()
    {
        var log = new LogLines();
        await using var payzo = server.StartWith(
            services => services.AddSingleton<ILoggerProvider>(log), settings: [("ConnectionStrings:Payzo", "Host=127.0.0.1;Port=1;Database=payzo;Username=payzo_app"), server.RedisOfItsOwn]);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var bank = Stage.BankKeyOf(server);

        for (var i = 0; i < 3; i++)
        {
            var said = await payzo.Http.TellAsync(BankNews.Sign(
                stranger, server.Bank.Address.AbsoluteUri, DateTimeOffset.UtcNow, BankNews.MoneyMoved, About(), change: (header, _) => header["kid"] = MessageKeys.Of(bank).KeyId));
            Assert.Equal((HttpStatusCode.BadRequest, "not-from-this-bank"), (said.Status, said.Problem));
        }

        Assert.DoesNotContain(log.All, line => line.Contains("test-banks", StringComparison.Ordinal));
    }

    /// <summary>
    /// A bank could say years later that a key was never its own, because only Payzo has written down which keys it had. So the first message that a key
    /// has checked takes it into the audit log, whose checkpoints give it a date (BANK-7). A key that has checked nothing proves nothing.
    /// </summary>
    [Fact]
    public async Task A_key_of_a_bank_goes_into_the_audit_log_with_the_first_message_that_it_has_checked()
    {
        const string name = "payzo_seen_keys";
        var database = await server.NewDatabaseAsync(name);
        using var keys = new KeysOfBank();
        await using var signpost = await keys.StartAsync(server.Bank);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var (first, second) = (keys.New(), keys.New());
        keys.Published = [first, second];

        var noted = new List<string>();
        foreach (var key in (ECDsa[])[first, first, second]) // and each time a server that has just started
        {
            await using var payzo = server.Start(clock, signpost.Setting, server.RedisOfItsOwn, database);
            Assert.Equal(HttpStatusCode.NoContent, (await payzo.Http.TellAsync(
                BankNews.Sign(key, server.Bank.Address.AbsoluteUri, clock.GetUtcNow(), BankNews.MoneyMoved, About()))).Status);
            noted.Add(await server.AskAsync("select string_agg(who || ' ' || details, ';' order by id) from admin.audit_records where what = 'bank-key-seen'", name));
        }

        Assert.Equal([Record(first), Record(first), $"{Record(first)};{Record(second)}"], noted);

        static string Record(ECDsa key) => $$"""payzo {"connection":"test-banks","key":"{{MessageKeys.Of(key).KeyId}}"}""";
    }

    /// <summary>Without its database Payzo can't keep the message, so the bank mustn't believe that Payzo has it.</summary>
    [Fact]
    public async Task While_the_database_is_away_the_bank_hears_that_it_should_come_again()
    {
        await using var payzo = server.StartWithoutDatabase();
        using var bank = Stage.BankKeyOf(server);

        var said = await payzo.Http.TellAsync(BankNews.Sign(bank, server.Bank.Address.AbsoluteUri, DateTimeOffset.UtcNow, BankNews.MoneyMoved, About()));

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "try-again"), (said.Status, said.Problem));
        Assert.NotNull(said.ComesAgainAfter);
    }

    /// <summary>
    /// What isn't signed counts for the address that it comes from, and never for the bank. So a stranger can stop only himself, and the bank goes on
    /// at the same moment.
    /// </summary>
    [Fact]
    public async Task A_stranger_who_floods_the_door_stops_only_himself()
    {
        await using var stage = Stage.Build(server, settings: [("Banks:MostFalseMessagesAMinute", "3"), ("Banks:MostMessagesAMinute", "4"), server.RedisOfItsOwn]);

        for (var i = 0; i < 6; i++)
        {
            var said = await stage.Http.TellAsync("a.b.c", from: "203.0.113.7");
            Assert.Equal((i, i < 3 ? HttpStatusCode.BadRequest : HttpStatusCode.TooManyRequests), (i, said.Status));
            Assert.Equal(i >= 3, said.ComesAgainAfter is not null);
        }

        // From the same address, also what is right has to wait now. From any other one it gets in.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GoodAsync("203.0.113.7")).Status);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal((i, HttpStatusCode.NoContent), (i, (await GoodAsync("198.51.100.20")).Status));
        }

        Task<Told> GoodAsync(string from) => stage.Http.TellAsync(stage.Sign(server, BankNews.MoneyMoved, About()), from: from);
    }

    /// <summary>Each message is kept, so a bank that sends without end could fill the database. It hears when it can go on.</summary>
    [Fact]
    public async Task A_bank_that_floods_the_door_has_to_wait_until_the_next_minute()
    {
        await using var stage = Stage.Build(server, settings: [("Banks:MostMessagesAMinute", "3"), server.RedisOfItsOwn]);
        var messages = Enumerable.Range(0, 4).Select(_ => stage.Sign(server, BankNews.MoneyMoved, About())).ToList();

        // The clock stands still, so all of it is in the same minute.
        foreach (var message in messages[..3])
        {
            Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(message)).Status);
        }

        var said = await stage.Http.TellAsync(messages[3]);
        Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-messages"), (said.Status, said.Problem));
        Assert.InRange(said.ComesAgainAfter!.Value, TimeSpan.FromSeconds(1), Minute);
        Assert.Equal("nothing", await stage.KeptOfAsync(messages[3]));

        stage.Clock.Advance(said.ComesAgainAfter.Value);
        Assert.Equal(HttpStatusCode.NoContent, (await stage.Http.TellAsync(messages[3])).Status);
    }

    /// <summary>A <c>camt.054</c> that is right in every way, about a payment that nobody has made.</summary>
    private static string About() => BankNews.Write(new Moved($"{Guid.NewGuid():N}", $"{Guid.NewGuid()}", "cloud", "100000000001", "750.00", "CRDT", "line-1"));

    /// <summary>The keys that the bank shows. The test says which they are, and whether the bank answers at all.</summary>
    private sealed class KeysOfBank : IDisposable
    {
        private readonly List<ECDsa> _all = [];
        private int _asked;

        public ECDsa[] Published { get; set; } = [];

        public bool IsSilent { get; set; }

        /// <summary>How often somebody has asked for them.</summary>
        public int Asked => _asked;

        public ECDsa New()
        {
            _all.Add(ECDsa.Create(ECCurve.NamedCurves.nistP256));
            return _all[^1];
        }

        public Task<WebApplication> StartAsync(TestBankServer bank) => Signpost.StartAsync(bank, signpost => signpost.MapGet("/.well-known/jwks", () =>
        {
            Interlocked.Increment(ref _asked);
            // Not an error of a server: Payzo would ask once more after a moment, by a clock that stands still here.
            return IsSilent ? Results.NotFound() : Results.Text(JsonSerializer.Serialize(MessageKeys.Publish(Published.Select(MessageKeys.Of))));
        }));

        public void Dispose() => _all.ForEach(key => key.Dispose());
    }
}
