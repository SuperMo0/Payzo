using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Tests.Accounts;
using Payzo.Server.Tests.Banks;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// Somebody approves a payment with Face ID or a fingerprint. The phone signs exactly this payment, the bank gets what it has signed, and
/// whatever isn't right moves nothing (docs/adr/0004-bank-connection.md, "The approval goes to the bank as proof").
/// </summary>
public sealed partial class FaceIdTests(PayzoServer server)
{
    /// <summary>What a new account has.</summary>
    private const long AllMoney = 25_000_000;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Whoever_has_Face_ID_on_pays_with_it_and_the_PIN_works_as_before()
    {
        var (payer, recipient) = (await server.NewPersonAsync("jasmine"), await server.NewPersonAsync("cloud"));
        using var phone = await payer.TurnOnFaceIdAsync();

        await payer.UntilAsync(await payer.PayAsync(recipient, 75_000, phone: phone), "completed");
        await payer.UntilAsync(await payer.PayAsync(recipient, 100), "completed");

        Assert.Equal((AllMoney - 75_100, AllMoney + 75_100), (await server.MoneyAsync(payer), await server.MoneyAsync(recipient)));
    }

    [Fact]
    public async Task The_phone_is_asked_for_its_own_passkey_and_has_to_check_the_person()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var other = await OnAnotherPhoneAsync(payer, server.Http);
        using var otherPhone = await other.TurnOnFaceIdAsync();
        var intent = await payer.IntentAsync(recipient, 100);

        var asked = await payer.AskPhoneAsync(intent);

        Assert.Equal(("required", "payzo.example"), (asked.GetProperty("userVerification").GetString(), asked.GetProperty("rpId").GetString()));
        Assert.Equal(phone.IdText, Assert.Single(asked.GetProperty("allowCredentials").EnumerateArray()).GetProperty("id").GetString());
        // At least 16 random bytes, which are new each time, and a hash.
        var again = await payer.AskPhoneAsync(intent);
        Assert.Equal((64, 64), (ChallengeIn(asked).Length, ChallengeIn(again).Length));
        Assert.NotEqual(ChallengeIn(asked)[..32], ChallengeIn(again)[..32]);
    }

    /// <summary>
    /// The bank checks it with the message that it gets and the public key, and with nothing that Payzo says. If anything about the payment
    /// were different, the hash would be another one.
    /// </summary>
    [Fact]
    public async Task The_bank_can_check_with_the_order_and_the_public_key_that_this_person_approved_exactly_this()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        using var phone = await payer.TurnOnFaceIdAsync();
        using var key = phone.PublicKey;
        using var another = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var payment = await payer.PayAsync(recipient, 75_000, phone: phone);
        var overAt = DateTimeOffset.Parse(
            await stage.AskAsync($"select expires_at from payments.intents where id = (select intent_id from payments.payments where id = '{payment}')"), CultureInfo.InvariantCulture);
        Assert.Equal("completed", await stage.TurnAsync(payment)); // the gateway reads the order as always

        var order = Assert.Single(BankCheck.OrdersIn(stage.Messenger));
        Assert.Null(order.WhyNot(key));
        Assert.Equal("the signature", order.WhyNot(another));
        Assert.Equal((phone.IdText, "0.00", overAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)), (order.Said("id"), order.Said("fee"), order.Said("until")));
        Assert.Equal(phone.PublicKeyBytes, order.Bytes("publicKey")); // the bank compares it with the one that it has
        var uetr = await stage.ReadAsync(payment, "uetr");
        Assert.Equal('4', uetr[14]); // ISO wants this version
        foreach (var (right, wrong) in ((string, string)[])
            [
                ("\"amount\":\"750.00\"", "\"amount\":\"7500.00\""), ("\"fee\":\"0.00\"", "\"fee\":\"1.00\""), (recipient.AccountNumber, payer.AccountNumber),
                (payer.AccountNumber, recipient.AccountNumber), ("\"bank\":\"cloud\"", "\"bank\":\"jasmine\""), (uetr, $"{Guid.NewGuid()}"),
                (order.Said("until"), "2030-01-01T00:00:00Z"),
            ])
        {
            Assert.Contains(right, order.Text(), StringComparison.Ordinal);
            Assert.Equal((right, "the payment"), (right, order.WhyNot(key, order.Text(text => text.Replace(right, wrong, StringComparison.Ordinal)))));
        }

        Assert.StartsWith("Passkey checked at ", order.Order.Descendants().Single(part => part.Name.LocalName == "Prtry").Value, StringComparison.Ordinal);
        // Whose key it is, the bank knows by itself. It gets no id of Payzo's for them, and no name.
        Assert.Equal(["authenticatorData", "clientDataJSON", "fee", "id", "publicKey", "salt", "signature", "until"], order.Approval.EnumerateObject().Select(part => part.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain($"{await stage.IdOfAsync(payer)}", order.Claims.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>For a PIN there is no proof. The message only says that Payzo has checked it, and when.</summary>
    [Fact]
    public async Task With_a_PIN_the_bank_hears_only_that_it_was_checked()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();

        await stage.TurnAsync(await payer.PayAsync(recipient, 100));

        var order = Assert.Single(BankCheck.OrdersIn(stage.Messenger));
        Assert.False(order.Claims.TryGetProperty("approval", out _));
        Assert.StartsWith("PIN checked at ", order.Order.Descendants().Single(part => part.Name.LocalName == "Prtry").Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// The challenge has a hash of the recipient's account number in it, and there are so few such numbers that a program can try them all. So a
    /// secret number is hashed along. Only the bank gets that one.
    /// </summary>
    [Fact]
    public async Task Nothing_that_the_phone_gets_gives_away_the_account_of_the_recipient()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        using var phone = await payer.TurnOnFaceIdAsync();
        var prepared = await payer.PrepareAsync(recipient.Phone, 75_000);
        var intent = prepared.Body.GetProperty("id").GetGuid();
        var (first, asked) = (await payer.Browser.PostAsync("/payments/options", new { intentId = intent }), await payer.Browser.PostAsync("/payments/options", new { intentId = intent }));
        var paid = await payer.ApproveWithAsync(intent, phone.Use(asked.Body.GetProperty("options")));
        var payment = paid.Body.GetProperty("id").GetGuid();
        Assert.Equal("completed", await stage.TurnAsync(payment));

        var order = Assert.Single(BankCheck.OrdersIn(stage.Messenger));
        var salt = order.Said("salt");
        Assert.True(Base64Url.DecodeFromChars(salt).Length >= 16);
        Answer[] seen =
        [
            prepared, first, asked, paid, await payer.Browser.GetAsync($"/payment-intents/{intent}"), await payer.Browser.GetAsync($"/payments/{payment}"),
            await payer.Browser.GetAsync("/payments"),
        ];
        foreach (var secret in (string[])[salt, recipient.AccountNumber, await stage.ReadAsync(payment, "uetr")])
        {
            Assert.All(seen, answer => Assert.DoesNotContain(secret, answer.Text, StringComparison.Ordinal));
        }

        // Whoever knows or guesses all the rest gets another hash without the secret number: with none, with an empty one, and with what stands beside the hash.
        var challenge = ChallengeIn(asked.Body.GetProperty("options"));
        Assert.Equal(challenge, order.Challenge);
        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(order.Text())), challenge[32..]);
        foreach (var guess in (string[])["", "\"salt\":\"\",", $"\"salt\":\"{Base64Url.EncodeToString(challenge.AsSpan(0, 32))}\","])
        {
            var text = order.Text(right => right.Replace($"\"salt\":\"{salt}\",", guess, StringComparison.Ordinal));
            Assert.NotEqual(SHA256.HashData(Encoding.UTF8.GetBytes(text)), challenge[32..]);
        }

        // And it is another one each time, or two challenges for the same payment would show the same hash.
        Assert.NotEqual(ChallengeIn(first.Body.GetProperty("options"))[32..], challenge[32..]);
    }

    /// <summary>Two requests at the same moment, a double tap, and an answer that got lost.</summary>
    [Fact]
    public async Task What_the_phone_has_signed_pays_once_however_often_it_comes()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var intent = await payer.IntentAsync(recipient, 50_000);
        var signed = phone.Use(await payer.AskPhoneAsync(intent));

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => (payer with { Browser = payer.Browser.Copy() }).ApproveWithAsync(intent, signed)));
        Assert.Equal((1, 7), (answers.Count(answer => answer.Status == HttpStatusCode.Created), answers.Count(answer => answer.Problem == "challenge-over")));
        var payment = answers.Single(answer => answer.Status == HttpStatusCode.Created).Body.GetProperty("id").GetGuid();
        await payer.UntilAsync(payment, "completed");

        // With the same key, as the app does it, it is the same request again. Then nobody looks at the proof any more, whichever it is.
        var (next, key) = (await payer.IntentAsync(recipient, 60_000), Guid.NewGuid());
        var proof = phone.Use(await payer.AskPhoneAsync(next));
        Answer[] same = [await payer.ApproveWithAsync(next, proof, key), await payer.ApproveWithAsync(next, proof, key), await payer.ApproveAsync(next, key: key)];
        Assert.All(same, answer => Assert.Equal(HttpStatusCode.Created, answer.Status));
        await payer.UntilAsync(Assert.Single(same.Select(answer => answer.Body.GetProperty("id").GetGuid()).Distinct()), "completed");

        Assert.Equal(AllMoney - 110_000, await server.MoneyAsync(payer));
    }

    /// <summary>
    /// The same payment in two windows of one phone. Only the last question counts, so what the first window signs is worth nothing, and it takes the question of
    /// the second one with it. Each of them only has to ask again.
    /// </summary>
    [Fact]
    public async Task Two_windows_that_ask_for_the_same_payment_can_both_go_on_and_pay_once()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var intent = await payer.IntentAsync(recipient, 50_000);
        var (first, second) = (phone.Use(await payer.AskPhoneAsync(intent)), phone.Use(await payer.AskPhoneAsync(intent)));

        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, first), "wrong-passkey");
        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, second), "challenge-over");

        var paid = await payer.ApproveAsync(intent, phone);
        var again = await payer.ApproveAsync(intent, phone); // the other window, which doesn't know that yet
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (paid.Status, again.Status));
        Assert.Equal(paid.Body.GetProperty("id").GetGuid(), again.Body.GetProperty("id").GetGuid());
        await payer.UntilAsync(paid.Body.GetProperty("id").GetGuid(), "completed");
        Assert.Equal(AllMoney - 50_000, await server.MoneyAsync(payer));
    }

    /// <summary>
    /// A try that failed needs a new challenge, and the payment stays as it was prepared. Nobody types anything again, and a wrong face is no
    /// wrong PIN: it counts nowhere.
    /// </summary>
    [Fact]
    public async Task After_a_wrong_answer_the_same_payment_is_approved_with_a_new_challenge_or_the_PIN()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var (intent, other) = (await payer.IntentAsync(recipient, 100), await payer.IntentAsync(recipient, 200));
        var asked = await payer.AskPhoneAsync(intent);
        var right = phone.Use(asked);
        phone.ChecksThePerson = false;

        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, phone.Use(asked)), "wrong-passkey");
        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, right), "challenge-over"); // no challenge gets two tries
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal("wrong-passkey", (await payer.ApproveAsync(intent, phone)).Problem);
        }

        Assert.Equal(4, (await payer.ApproveAsync(intent, "999111")).Body.GetProperty("triesLeft").GetInt32());
        phone.ChecksThePerson = true;
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent, phone)).Status);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(other)).Status);
    }

    /// <summary>Everything that the phone and its browser say about themselves is under the signature, and has to be right.</summary>
    [Fact]
    public async Task What_the_phone_signed_has_to_be_complete_and_from_our_own_page()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var intent = await payer.IntentAsync(recipient, 50_000);
        var accepted = new List<string>();
        foreach (var (what, change) in ((string, Action<PasskeyMaker>)[])
            [
                ("nobody was checked", phone => phone.ChecksThePerson = false),
                ("a new key, and no approval", phone => phone.SaysItDid = "webauthn.create"),
                ("anybody on the way could be this page", phone => phone.Origin = "http://payzo.example"),
                ("a longer name", phone => phone.Origin = "https://payzo.example.evil.example"),
                ("a page below ours", phone => phone.Origin = "https://evil.payzo.example"),
                ("another port", phone => phone.Origin = "https://payzo.example:8443"),
                ("a developer's computer", phone => phone.Origin = "http://localhost:8080"),
                ("no page", phone => phone.Origin = "null"),
                ("ours inside another", phone => phone.IsInsideAnotherPage = true),
                ("another domain", phone => phone.Domain = "evil.example"),
                ("no domain, with an excuse that nobody has signed", phone => (phone.Domain, phone.SaysItsKeyIsOfTheOldKind) = ("", true)),
                ("somebody else's", phone => phone.SaysItBelongsTo = $"{Guid.NewGuid()}"),
                ("another kind of key than before", phone => phone.CanBeShared = false),
                ("a book, which would go to the bank", phone => phone.BrowserAdds = new('x', 8_000)),
            ])
        {
            var refused = await payer.ApproveAsync(intent, phone.But(change));
            if ((refused.Status, refused.Problem) != (HttpStatusCode.BadRequest, "wrong-passkey"))
            {
                accepted.Add($"{what}: {refused.Status} {refused.Problem}");
            }
        }

        Assert.True(accepted is [], string.Join(", ", accepted));

        var signed = JsonSerializer.Serialize(phone.Use(await payer.AskPhoneAsync(intent)));
        foreach (var nonsense in (string[])
            [
                "\"nonsense\"", "1", "[]", "{}", $$"""{ "id": "{{phone.IdText}}", "type": "public-key" }""", $$"""{ "id": "{{phone.IdText}}", "rawId": "{{phone.IdText}}", "type": "public-key", "response": {} }""",
                BrokenPart().Replace(signed, "$1AAAA\""), BrokenPart().Replace(signed, "$1\""), BrokenPart().Replace(signed, "$1!\""), signed[..^1] + ",\"id\":null}",
                signed.Replace("public-key", "password", StringComparison.Ordinal),
            ])
        {
            await payer.AskPhoneAsync(intent);
            var refused = await payer.Browser.PostWithKeyAsync("/payments", $$"""{ "intentId": "{{intent}}", "passkey": {{nonsense}} }""");
            Assert.Equal((nonsense, HttpStatusCode.BadRequest), (nonsense, refused.Status));
            Assert.Equal((nonsense, "wrong-passkey"), (nonsense, refused.Problem));
        }

        await NothingMovedAsync(payer, intent);
        phone.BrowserAdds = "browsers add a word now and then"; // the W3C says so
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent, phone)).Status);
    }

    /// <summary>What was signed for one thing is worth nothing for another: not for another payment, and not between paying and all the rest.</summary>
    [Fact]
    public async Task A_challenge_counts_only_for_the_payment_that_it_was_made_for()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var (small, large) = (await payer.IntentAsync(recipient, 100), await payer.IntentAsync(recipient, 5_000_000));

        // Nobody has asked for the large one yet, and then somebody has.
        await RefusedAsync(payer, large, await payer.ApproveWithAsync(large, phone.Use(await payer.AskPhoneAsync(small))), "challenge-over");
        var (forSmall, forLarge) = (phone.Use(await payer.AskPhoneAsync(small)), phone.Use(await payer.AskPhoneAsync(large)));
        await RefusedAsync(payer, large, await payer.ApproveWithAsync(large, forSmall), "wrong-passkey");
        await RefusedAsync(payer, small, await payer.ApproveWithAsync(small, forLarge), "wrong-passkey");

        // Unlocking, approving something else, and choosing where money arrives.
        foreach (var (address, body) in ((string, object?)[])
            [("/session/unlock/options", null), ("/approvals/options", new { @for = "changePin" }), ("/receiving-account/options", new { account = payer.Account })])
        {
            var signed = phone.Use(await payer.Browser.AskAsync(address, body));
            await RefusedAsync(payer, small, await payer.ApproveWithAsync(small, signed), "challenge-over");
            await payer.AskPhoneAsync(small);
            await RefusedAsync(payer, small, await payer.ApproveWithAsync(small, signed), "wrong-passkey");
        }

        // And the other way round.
        await payer.Browser.AskAsync("/approvals/options", new { @for = "changePin" });
        var paying = phone.Use(await payer.AskPhoneAsync(small));
        Assert.Equal("wrong-passkey", (await payer.Browser.PostAsync("/approvals", new { @for = "changePin", passkey = paying })).Problem);
        Assert.Equal("wrong-passkey", (await payer.Browser.PostAsync("/session/unlock", new { passkey = paying })).Problem);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveWithAsync(small, paying)).Status); // that has used nothing up
    }

    [Fact]
    public async Task Nobody_pays_with_the_passkey_of_somebody_else_or_of_another_phone()
    {
        var (payer, recipient, thief) = (await server.NewPersonAsync(), await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        using var thiefsPhone = await thief.TurnOnFaceIdAsync();
        var other = await OnAnotherPhoneAsync(payer, server.Http);
        var intent = await payer.IntentAsync(recipient, 50_000);

        // Somebody holds the open phone, and signs with their own, honestly or not.
        await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, thiefsPhone), "wrong-passkey");
        thiefsPhone.SaysItBelongsTo = $"{await server.IdOfAsync(payer.Phone)}";
        await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, thiefsPhone), "wrong-passkey");
        using var pretender = new PasskeyMaker { Id = phone.Id, SaysItBelongsTo = thiefsPhone.SaysItBelongsTo };
        await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, pretender), "wrong-passkey");
        // For them, the payment isn't there.
        Assert.Equal((HttpStatusCode.NotFound, "unknown-intent"), await ProblemOfAsync(thief, intent));
        var signed = phone.Use(await payer.AskPhoneAsync(intent));
        await RefusedAsync(payer, intent, await thief.ApproveWithAsync(intent, signed), "unknown-intent", HttpStatusCode.NotFound);

        // The same person with a second phone, where Face ID is off. Then it is on, with a passkey of its own.
        Assert.Equal((HttpStatusCode.Conflict, "no-passkey"), await ProblemOfAsync(other, intent));
        await RefusedAsync(payer, intent, await other.ApproveWithAsync(intent, signed), "challenge-over");
        using var otherPhone = await other.TurnOnFaceIdAsync();
        await RefusedAsync(payer, intent, await other.ApproveWithAsync(intent, otherPhone.Use(await payer.AskPhoneAsync(intent))), "challenge-over"); // asked on the first phone
        await other.AskPhoneAsync(intent);
        await RefusedAsync(payer, intent, await other.ApproveWithAsync(intent, otherPhone.Use(await payer.AskPhoneAsync(intent))), "wrong-passkey");
        await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, otherPhone), "wrong-passkey");
        await RefusedAsync(payer, intent, await other.ApproveAsync(intent, phone), "wrong-passkey");

        // Each approves with its own, also what was prepared on the other one: it is the same person.
        Assert.Equal(HttpStatusCode.Created, (await other.ApproveAsync(intent, otherPhone)).Status);
    }

    /// <summary>The intent lasts for two minutes, and with it everything that was asked for it.</summary>
    [Fact]
    public async Task What_was_signed_too_late_pays_nothing()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var copy = server.Start(clock);
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var (early, late) = (await payer.IntentAsync(recipient, 100), await payer.IntentAsync(recipient, 200));
        var (forEarly, forLate) = (phone.Use(await payer.AskPhoneAsync(early)), phone.Use(await payer.AskPhoneAsync(late)));

        clock.Advance(TimeSpan.FromSeconds(119));
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveWithAsync(early, forEarly)).Status);
        clock.Advance(TimeSpan.FromSeconds(1));
        await RefusedAsync(payer, late, await payer.ApproveWithAsync(late, forLate), "intent-over", HttpStatusCode.Conflict);
        Assert.Equal((HttpStatusCode.Conflict, "intent-over"), await ProblemOfAsync(payer, late)); // nobody looks at their phone in vain
    }

    /// <summary>The passkey itself still counts, because another phone of this person shares it. This phone must not any more.</summary>
    [Fact]
    public async Task Once_Face_ID_is_off_nothing_that_was_asked_before_counts()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var other = await OnAnotherPhoneAsync(payer, server.Http);
        await other.Browser.ApproveAsync("addPasskey");
        var shared = phone.Use(await other.Browser.AskAsync("/me/passkey/options", property: "existing"));
        Assert.Equal(HttpStatusCode.NoContent, (await other.Browser.SendAsync(HttpMethod.Put, "/me/passkey", new { passkey = shared })).Status);
        var intent = await payer.IntentAsync(recipient, 50_000);
        var signed = phone.Use(await payer.AskPhoneAsync(intent));

        await payer.Browser.ApproveAsync("removePasskey");
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.SendAsync(HttpMethod.Delete, "/me/passkey")).Status);

        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, signed), "challenge-over");
        Assert.Equal((HttpStatusCode.Conflict, "no-passkey"), await ProblemOfAsync(payer, intent));
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent)).Status);
        Assert.Equal(HttpStatusCode.Created, (await other.ApproveAsync(await payer.IntentAsync(recipient, 100), phone)).Status);
    }

    /// <summary>Five wrong PINs lock payments for the whole person. That holds for both ways to approve one, also for what was signed before.</summary>
    [Fact]
    public async Task While_payments_are_locked_Face_ID_pays_nothing_either()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var intent = await payer.IntentAsync(recipient, 50_000);
        var signed = phone.Use(await payer.AskPhoneAsync(intent));
        for (var i = 0; i < 5; i++)
        {
            await payer.ApproveAsync(intent, "999111");
        }

        await RefusedAsync(payer, intent, await payer.ApproveWithAsync(intent, signed), "payments-locked", HttpStatusCode.Forbidden);
        Assert.Equal((HttpStatusCode.Forbidden, "payments-locked"), await ProblemOfAsync(payer, intent));
    }

    /// <summary>
    /// ADR 0003, rule 5. On a phone where five wrong PINs were typed, the right one only unlocks, because somebody may be guessing there with a copy of
    /// its cookie. They don't have the passkey. So once payments are open again for the whole person, Face ID pays there, from the first step on.
    /// </summary>
    [Fact]
    public async Task On_a_phone_that_has_used_up_its_PINs_Face_ID_pays_and_the_PIN_does_not()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var other = await OnAnotherPhoneAsync(payer, server.Http); // Face ID is off there
        var intent = await payer.IntentAsync(recipient, 100);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("wrong-pin", (await payer.ApproveAsync(intent, "999111")).Problem);
        }

        // That locks payments for the person, so nobody pays anywhere, whatever they show.
        Assert.Equal(("payments-locked", "newPin"), await BeforePayingAsync(payer));
        Assert.Equal(("payments-locked", "newPin"), await BeforePayingAsync(other));
        Assert.Equal((HttpStatusCode.Forbidden, "payments-locked"), await ProblemOfAsync(payer, intent));

        const string newPin = "730264";
        Assert.Equal(HttpStatusCode.OK, (await payer.Browser.ApproveAsync("changePin", phone)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.SendAsync(HttpMethod.Put, "/me/pin", new { pin = newPin })).Status);

        Assert.Equal((null, null), await BeforePayingAsync(payer));
        var next = await payer.IntentAsync(recipient, 200);
        await RefusedAsync(payer, next, await payer.ApproveAsync(next, newPin), "sign-in-again", HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(next, phone)).Status);

        // Without Face ID, nothing on this phone pays any more, and the app hears it before anybody types an amount. The other phone goes on.
        await payer.Browser.ApproveAsync("removePasskey", phone);
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.SendAsync(HttpMethod.Delete, "/me/passkey")).Status);
        Assert.Equal(("sign-in-again", "signInAgain"), await BeforePayingAsync(payer));
        Assert.Equal((null, null), await BeforePayingAsync(other));

        async Task<(string? Problem, string? Lock)> BeforePayingAsync(Person person) => (
            (await person.PrepareAsync(recipient.Phone, 300)).Problem, (await person.Browser.GetAsync("/me")).Body.GetProperty("paymentLock").GetString());
    }

    /// <summary>A counter that goes back would mean that somebody has copied the key. Paying and unlocking count together. One that always says zero is fine.</summary>
    [Fact]
    public async Task A_counter_that_counts_never_goes_back()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(await payer.IntentAsync(recipient, 100), phone)).Status);
        phone.Counter = 7;
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(await payer.IntentAsync(recipient, 200), phone)).Status);

        Assert.Equal("wrong-passkey", (await payer.Browser.UnlockAsync(phone)).Problem);
        var intent = await payer.IntentAsync(recipient, 300);
        foreach (var counter in (uint[])[7, 6, 0])
        {
            phone.Counter = counter;
            await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, phone), "wrong-passkey");
        }

        phone.Counter = 8;
        Assert.Equal(HttpStatusCode.NoContent, (await payer.Browser.UnlockAsync(phone)).Status);
        await RefusedAsync(payer, intent, await payer.ApproveAsync(intent, phone), "wrong-passkey");
        phone.Counter = 9;
        Assert.Equal(HttpStatusCode.Created, (await payer.ApproveAsync(intent, phone)).Status);
    }

    /// <summary>
    /// The recipient's money arrives in another account since, or somebody has changed what was prepared. The request never says an amount or a
    /// recipient, so there is nothing else to change.
    /// </summary>
    [Fact]
    public async Task A_payment_that_changed_after_the_person_saw_it_is_not_paid()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient, thief) = (await stage.NewPersonAsync(), await stage.NewPersonAsync(), await stage.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        foreach (var change in (string[])["amount = amount * 10", "fee = 1", $"recipient_id = '{await stage.IdOfAsync(thief)}'"])
        {
            var changed = await payer.IntentAsync(recipient, 100);
            var before = phone.Use(await payer.AskPhoneAsync(changed));
            await stage.AskAsync($"update payments.intents set {change} where id = '{changed}'");

            var refused = await payer.ApproveWithAsync(changed, before);
            Assert.Equal((change, HttpStatusCode.NotFound, "unknown-intent"), (change, refused.Status, refused.Problem));
            Assert.Equal((HttpStatusCode.NotFound, "unknown-intent"), await ProblemOfAsync(payer, changed));
        }

        var accounts = await recipient.Browser.LinkAtAsync(server.Bank, "cloud");
        var intent = await payer.IntentAsync(recipient, 100);
        var signed = phone.Use(await payer.AskPhoneAsync(intent));
        Assert.Equal(HttpStatusCode.NoContent, (await recipient.Browser.ReceiveAtAsync(accounts[1].Id)).Status);
        var over = await payer.ApproveWithAsync(intent, signed);
        Assert.Equal((HttpStatusCode.Conflict, "recipient-changed"), (over.Status, over.Problem));
        Assert.Equal("0", await stage.AskAsync($"select count(*) from payments.payments where customer_id = '{await stage.IdOfAsync(payer)}'"));
    }

    /// <summary>"I never paid that": the log says with which passkey, and has nothing in it that names a phone or a person.</summary>
    [Fact]
    public async Task The_audit_log_says_with_which_passkey_a_payment_was_approved()
    {
        var (payer, recipient) = (await server.NewPersonAsync(), await server.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var (payerId, recipientId) = (await server.IdOfAsync(payer.Phone), await server.IdOfAsync(recipient.Phone));
        var passkey = await server.AskAsync($"select id from accounts.passkeys where customer_id = '{payerId}'");
        var intent = await payer.IntentAsync(recipient, 50_000);

        var payment = (await payer.ApproveAsync(intent, phone)).Body.GetProperty("id").GetGuid();

        Assert.Equal(
            $$"""customer/{{payerId}} {"intent":"{{intent}}","with":"passkey","passkey":"{{passkey}}","amount":50000,"fee":0,"recipient":"{{recipientId}}"}""",
            await server.AskAsync($"select who || ' ' || details from admin.audit_records where payment_id = '{payment}' and what = 'payment-approved'"));
    }

    /// <summary>
    /// What the phone signed is there as long as the order may have to go out again, and each copy of the order has it. Once the bank has shown
    /// that it has the order, it is gone.
    /// </summary>
    [Fact]
    public async Task An_order_that_goes_out_again_has_the_same_approval_until_the_bank_has_it()
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync("jasmine"), await stage.NewPersonAsync("cloud"));
        using var phone = await payer.TurnOnFaceIdAsync();
        using var key = phone.PublicKey;
        var payment = await payer.PayAsync(recipient, 75_000, phone: phone);
        var kept = await stage.ReadAsync(payment, "signed_approval");
        Assert.All([phone.IdText, "clientDataJSON", "salt", recipient.AccountNumber], part => Assert.DoesNotContain(part, kept, StringComparison.Ordinal));

        stage.Messenger.Orders = Messenger.AnswerLost; // the bank has it and moves the money, and Payzo doesn't know
        stage.Messenger.Questions = Messenger.Lost;
        await stage.TurnAsync(payment);
        Assert.Equal("kept", await SignedOfAsync(stage, payment));
        stage.Messenger.Orders = Messenger.Through;
        await stage.TurnAsync(payment, 2 * Minute / 60);
        Assert.Equal("gone", await SignedOfAsync(stage, payment));

        var orders = BankCheck.OrdersIn(stage.Messenger);
        Assert.Equal(2, orders.Select(order => order.Number).Distinct().Count());
        Assert.All(orders, order => Assert.Null(order.WhyNot(key)));
        Assert.Single(orders.Select(order => order.Approval.GetRawText()).Distinct());
        stage.Messenger.Questions = Messenger.Through;
        Assert.Equal("completed", await stage.TurnAsync(payment, Minute));
        Assert.Equal(AllMoney - 75_000, await stage.MoneyAsync(payer));
    }

    /// <summary>
    /// However a payment ends or gets stuck, what the phone signed goes a minute after the last moment in which an order can go out, and not before: another copy of
    /// the server may have a slower clock. Only if somebody has changed the payment does it stay for a day, because nobody looks at that one sooner.
    /// </summary>
    [Fact]
    public async Task What_the_phone_signed_is_gone_also_if_no_bank_ever_gets_it()
    {
        await using var stage = Stage.Build(server);
        var recipient = await stage.NewPersonAsync();
        // Everybody pays at the same moment, because their phones lock after five minutes.
        var (unreached, left, forged, refused) = (await PayAsync(), await PayAsync(), await PayAsync(), await PayAsync());
        Assert.All(await Task.WhenAll(new[] { unreached, left, forged, refused }.Select(one => SignedOfAsync(stage, one.Payment))), signed => Assert.Equal("kept", signed));
        // With a PIN there never is any.
        Assert.Equal("gone", await SignedOfAsync(stage, await recipient.PayAsync(unreached.Payer, 100)));

        // The person has removed the account, so it is refused before anything went out.
        await stage.RemoveAccountAsync(refused.Payer);
        Assert.Equal("refused", await stage.TurnAsync(refused.Payment));
        Assert.Equal("gone", await SignedOfAsync(stage, refused.Payment));

        // Here the server stops right before the order goes out, and nobody takes care of it for a while.
        Assert.True(await stage.MayGoOutAsync(left.Payment));
        // Here somebody has changed the amount in the database, so nobody sends it, or asks about it.
        await stage.AskAsync($"update payments.payments set amount = 200 where id = '{forged.Payment}'");
        await stage.TurnAsync(forged.Payment);
        Assert.Equal("BadSeal", await stage.ReportsAsync(forged.Payment));
        // And here the bank can't be reached. As long as there is time, the order may still go out.
        stage.Messenger.Orders = stage.Messenger.Questions = Messenger.Lost;
        await stage.TurnAsync(unreached.Payment);
        Assert.Equal("checking", await stage.TurnAsync(unreached.Payment, 4 * Minute));
        Assert.Equal("checking", await stage.TurnAsync(unreached.Payment, 1.5 * Minute)); // here nobody sends it any more
        Assert.Equal(("kept", "kept"), (await SignedOfAsync(stage, unreached.Payment), await SignedOfAsync(stage, left.Payment)));

        stage.Clock.Advance(1.5 * Minute);
        foreach (var payment in (Guid[])[unreached.Payment, left.Payment])
        {
            Assert.Equal(("checking", "gone"), (await stage.TurnAsync(payment), await SignedOfAsync(stage, payment)));
        }

        Assert.Equal("kept", await SignedOfAsync(stage, forged.Payment));
        Assert.Equal(("sending", "gone"), (await stage.TurnAsync(forged.Payment, TimeSpan.FromDays(1)), await SignedOfAsync(stage, forged.Payment)));

        async Task<(Person Payer, Guid Payment)> PayAsync()
        {
            var payer = await stage.NewPersonAsync();
            using var phone = await payer.TurnOnFaceIdAsync();
            return (payer, await payer.PayAsync(recipient, 100, phone: phone));
        }
    }

    /// <summary>
    /// Somebody can write to the database. They take away what the phone signed, or put that of another payment in its place. The bank must never
    /// read that a passkey was checked, without the proof.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("(select signed_approval from payments.payments where id = '{other}')")]
    [InlineData("'nonsense'")]
    public async Task A_payment_whose_signature_somebody_took_away_or_changed_is_not_sent(string instead)
    {
        await using var stage = Stage.Build(server);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var (payment, other) = (await payer.PayAsync(recipient, 50_000, phone: phone), await payer.PayAsync(recipient, 100, phone: phone));
        await stage.AskAsync($"update payments.payments set signed_approval = {instead.Replace("{other}", $"{other}", StringComparison.Ordinal)} where id = '{payment}'");

        await stage.TurnAsync(payment);

        Assert.Empty(stage.Messenger.AllOrders);
        Assert.Equal("BadSeal", await stage.ReportsAsync(payment));
        Assert.Equal(AllMoney, await stage.MoneyAsync(payer));
        Assert.Equal("completed", await stage.TurnAsync(other)); // the one beside it is all right
    }

    /// <summary>With the most talkative log, and also when something is wrong with it. Whoever has the log could otherwise tell phones and accounts apart.</summary>
    [Fact]
    public async Task No_log_no_trace_and_no_answer_has_anything_in_it_that_the_phone_signed()
    {
        await using var stage = Stage.Build(server, database: await server.NewDatabaseAsync("payzo_face_quietly"), settings: ("Logging:LogLevel:Default", "Trace"));
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        using var phone = await payer.TurnOnFaceIdAsync();
        var traced = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => traced.Enqueue(string.Join(
                ' ', [activity.DisplayName, activity.StatusDescription, .. activity.TagObjects.Concat(activity.Events.SelectMany(one => one.Tags)).Select(tag => $"{tag.Key}={tag.Value}")])),
        };
        ActivitySource.AddActivityListener(listener);
        var (secrets, answers) = (new List<string> { phone.IdText, Base64Url.EncodeToString(phone.PublicKeyBytes), Convert.ToBase64String(phone.Id) }, new List<Answer>());

        foreach (var (amount, change) in ((long, Action<PasskeyMaker>)[])
            [(100, _ => { }), (200, one => one.ChecksThePerson = false), (300, one => one.Origin = "https://evil.example"), (400, one => one.Domain = "evil.example")])
        {
            var intent = await payer.IntentAsync(recipient, amount);
            var asked = await payer.AskPhoneAsync(intent);
            change(phone);
            var signed = JsonSerializer.SerializeToElement(phone.Use(asked));
            secrets.Add(asked.GetProperty("challenge").GetString()!);
            secrets.AddRange(from part in signed.GetProperty("response").EnumerateObject() select part.Value.GetString()!);
            answers.Add(await payer.ApproveWithAsync(intent, signed));
            answers.Add(await payer.ApproveWithAsync(intent, signed)); // its challenge is over
        }

        await stage.TurnAsync(answers[0].Body.GetProperty("id").GetGuid());
        secrets.Add(Assert.Single(BankCheck.OrdersIn(stage.Messenger)).Said("salt"));

        // Both were listening.
        Assert.Contains(traced, one => one.Contains("insert into payments.first_results", StringComparison.Ordinal));
        Assert.Contains(stage.Log.All, line => line.Contains("A passkey didn't fit customer", StringComparison.Ordinal));
        Assert.All(secrets.Distinct(), secret => Assert.DoesNotContain(stage.Log.All.Concat(traced).Concat(answers.Select(answer => answer.Text)), line => line.Contains(secret, StringComparison.Ordinal)));
    }

    private static byte[] ChallengeIn(JsonElement options) => Base64Url.DecodeFromChars(options.GetProperty("challenge").GetString()!);

    private static Task<string> SignedOfAsync(Stage stage, Guid payment) => stage.ReadAsync(payment, "case when signed_approval is null then 'gone' else 'kept' end");

    /// <summary>What somebody hears who wants to approve an intent with their phone.</summary>
    private static async Task<(HttpStatusCode Status, string? Problem)> ProblemOfAsync(Person person, Guid intent)
    {
        var answer = await person.Browser.PostAsync("/payments/options", new { intentId = intent });
        return (answer.Status, answer.Problem);
    }

    /// <summary>The same person, who has signed in on a second phone too.</summary>
    private static async Task<Person> OnAnotherPhoneAsync(Person person, HttpClient http)
    {
        var other = new Browser(http);
        await other.ProveAsync(person.Phone);
        Assert.Equal(HttpStatusCode.NoContent, (await other.SignInAsync()).Status);
        return person with { Browser = other };
    }

    private async Task RefusedAsync(Person payer, Guid intent, Answer answer, string problem, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal((status, problem), (answer.Status, answer.Problem));
        await NothingMovedAsync(payer, intent);
    }

    private async Task NothingMovedAsync(Person payer, Guid intent)
    {
        Assert.Equal("0", await server.AskAsync($"select count(*) from payments.payments where intent_id = '{intent}'"));
        Assert.True((await payer.Browser.GetAsync($"/payment-intents/{intent}")).Body.GetProperty("paymentId").ValueKind == JsonValueKind.Null);
    }

    [GeneratedRegex("(\"(?:clientDataJSON|authenticatorData|signature)\":\")[^\"]*\"")]
    private static partial Regex BrokenPart();
}
