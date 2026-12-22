using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Time.Testing;
using Payzo.Server.Modules.Accounts.Passkeys;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Face ID and fingerprints, which are passkeys: turning them on, unlocking with them, and all that is refused.</summary>
public sealed class PasskeyTests(PayzoServer server) : IAsyncLifetime
{
    private static readonly TimeSpan FiveMinutes = TimeSpan.FromMinutes(5);

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly PasskeyMaker _faceId = new();
    private PayzoServer.RunningServer _copy = null!;
    private Browser _phone = null!;
    private string _number = null!;

    public async ValueTask InitializeAsync()
    {
        _copy = server.Start(_clock);
        _phone = new Browser(_copy.Http);
        _number = await _phone.SignUpWithNewNumberAsync();
        Assert.False(await _phone.IsAsync("hasPasskey"));
        await _phone.TurnOnFaceIdAsync(_faceId);
    }

    public ValueTask DisposeAsync()
    {
        _faceId.Dispose();
        return _copy.DisposeAsync();
    }

    [Fact]
    public async Task Whoever_turned_it_on_unlocks_with_it()
    {
        Assert.True(await _phone.IsAsync("hasPasskey"));
        _clock.Advance(FiveMinutes);
        Assert.False(await _phone.SeesPersonAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);

        Assert.True(await _phone.SeesPersonAsync());
        // The PIN still works too.
        _clock.Advance(FiveMinutes);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
    }

    [Fact]
    public async Task The_phone_is_told_to_check_the_person_with_what_it_has_itself()
    {
        await _phone.ApproveAsync("addPasskey");
        var making = await _phone.AskAsync("/me/passkey/options", property: "new");
        var using_ = await _phone.AskAsync("/session/unlock/options");

        var wanted = making.GetProperty("authenticatorSelection");
        Assert.Equal("required", wanted.GetProperty("userVerification").GetString());
        Assert.Equal("platform", wanted.GetProperty("authenticatorAttachment").GetString());
        Assert.Equal("required", using_.GetProperty("userVerification").GetString());
        Assert.Equal("payzo.example", making.GetProperty("rp").GetProperty("id").GetString());
        Assert.Equal("payzo.example", using_.GetProperty("rpId").GetString());
        Assert.Equal(_faceId.IdText, Assert.Single(using_.GetProperty("allowCredentials").EnumerateArray()).GetProperty("id").GetString());
        // The phone keeps this name, and shows it to whoever looks through its passkeys.
        Assert.Equal($"+963••••••{_number[^3..]}", making.GetProperty("user").GetProperty("name").GetString());
        Assert.DoesNotContain(_number[4..^3], making.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(32, Convert.FromBase64String($"{making.GetProperty("challenge").GetString()!.Replace('-', '+').Replace('_', '/')}=").Length);
    }

    /// <summary>A passkey that several phones share always says that it was used zero times. Others count.</summary>
    [Fact]
    public async Task A_counter_that_stays_at_zero_is_fine_and_one_that_counts_never_goes_back()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
        }

        _faceId.Counter = 7;
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
        foreach (var copied in (uint[])[7, 6, 0])
        {
            _faceId.Counter = copied;
            Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(_faceId)).Problem);
        }

        _faceId.Counter = 8;
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
    }

    [Fact]
    public async Task A_challenge_works_once_also_at_the_same_moment()
    {
        _clock.Advance(FiveMinutes);
        var signed = _faceId.Use(await _phone.AskAsync("/session/unlock/options"));

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _phone.Copy().PostAsync("/session/unlock", new { passkey = signed })));

        Assert.Equal(1, answers.Count(answer => answer.Status == HttpStatusCode.NoContent));
        Assert.Equal(7, answers.Count(answer => answer.Problem == "challenge-over"));
        _clock.Advance(FiveMinutes);
        Assert.Equal("challenge-over", (await _phone.PostAsync("/session/unlock", new { passkey = signed })).Problem);
        Assert.False(await _phone.SeesPersonAsync());
    }

    [Fact]
    public async Task A_wrong_answer_uses_the_challenge_up()
    {
        var options = await _phone.AskAsync("/session/unlock/options");
        var right = _faceId.Use(options);
        _faceId.ChecksThePerson = false;

        Assert.Equal("wrong-passkey", (await _phone.PostAsync("/session/unlock", new { passkey = _faceId.Use(options) })).Problem);
        Assert.Equal("challenge-over", (await _phone.PostAsync("/session/unlock", new { passkey = right })).Problem);
    }

    [Fact]
    public async Task A_challenge_lasts_five_minutes()
    {
        foreach (var (late, problem) in ((TimeSpan, string?)[])[(FiveMinutes - TimeSpan.FromSeconds(1), null), (FiveMinutes, "challenge-over")])
        {
            var signed = _faceId.Use(await _phone.AskAsync("/session/unlock/options"));
            _clock.Advance(late);
            Assert.Equal(problem, (await _phone.PostAsync("/session/unlock", new { passkey = signed })).Problem);
        }
    }

    [Fact]
    public async Task A_challenge_counts_only_for_the_phone_and_the_purpose_it_was_made_for()
    {
        var other = await SignInOnAnotherPhoneAsync();
        await UseExistingAsync(other);
        var mine = await _phone.AskAsync("/session/unlock/options");
        var theirs = await other.AskAsync("/session/unlock/options");

        Assert.Equal("wrong-passkey", (await _phone.PostAsync("/session/unlock", new { passkey = _faceId.Use(theirs) })).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await other.PostAsync("/session/unlock", new { passkey = _faceId.Use(theirs) })).Status);

        // Unlocking is no approval, and one approval is no other.
        var unlocking = await _phone.AskAsync("/session/unlock/options");
        var changing = await _phone.AskAsync("/approvals/options", Approval("changePin"));
        var removing = await _phone.AskAsync("/approvals/options", Approval("removePasskey"));
        Assert.Equal("wrong-passkey", (await _phone.PostAsync("/approvals", Approval("changePin", _faceId.Use(unlocking)))).Problem);
        Assert.Equal("wrong-passkey", (await _phone.PostAsync("/approvals", Approval("removePasskey", _faceId.Use(changing)))).Problem);
        Assert.Equal("wrong-passkey", (await _phone.PostAsync("/session/unlock", new { passkey = _faceId.Use(removing) })).Problem);
        Assert.Equal("approval-needed", (await _phone.SendAsync(HttpMethod.Put, "/me/pin", new { pin = "730264" })).Problem);
        Assert.NotEqual(mine.GetProperty("challenge").GetString(), unlocking.GetProperty("challenge").GetString());
    }

    [Fact]
    public async Task Somebody_elses_passkey_is_refused()
    {
        var thief = new Browser(_copy.Http);
        var thiefsNumber = await thief.SignUpWithNewNumberAsync();
        using var thiefsFace = await thief.TurnOnFaceIdAsync();
        _clock.Advance(FiveMinutes);

        // The thief holds this person's locked phone, and signs its challenge with their own passkey, honestly or not.
        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(thiefsFace)).Problem);
        thiefsFace.SaysItBelongsTo = $"{await server.IdOfAsync(_number)}";
        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(thiefsFace)).Problem);
        using var pretender = new PasskeyMaker { Id = _faceId.Id, SaysItBelongsTo = thiefsFace.SaysItBelongsTo };
        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(pretender)).Problem);
        Assert.False(await _phone.SeesPersonAsync());

        // And this person's own passkey doesn't open the thief's session, or anybody's who says it does.
        _faceId.SaysItBelongsTo = $"{await server.IdOfAsync(thiefsNumber)}";
        Assert.Equal("wrong-passkey", (await thief.UnlockAsync(_faceId)).Problem);
    }

    [Fact]
    public async Task What_the_phone_signed_has_to_be_complete_and_from_our_own_page()
    {
        _clock.Advance(FiveMinutes);
        foreach (var change in (Action<PasskeyMaker>[])
            [
                phone => phone.ChecksThePerson = false,
                phone => phone.Origin = "http://payzo.example", // anybody on the way could be this page
                phone => phone.Origin = "https://payzo.example.evil.example",
                phone => phone.Origin = "https://evil.payzo.example",
                phone => phone.Origin = "https://payzo.example:8443",
                phone => phone.Origin = "http://localhost:8080",
                phone => phone.Origin = "null",
                phone => phone.IsInsideAnotherPage = true,
                phone => phone.Domain = "evil.example",
            ])
        {
            var (origin, domain) = (_faceId.Origin, _faceId.Domain);
            change(_faceId);
            Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(_faceId)).Problem);
            (_faceId.Origin, _faceId.Domain, _faceId.ChecksThePerson, _faceId.IsInsideAnotherPage) = (origin, domain, true, false);
        }

        foreach (var nonsense in (object[])["nonsense", 1, new { }, new { id = _faceId.IdText, type = "public-key" }])
        {
            await _phone.AskAsync("/session/unlock/options");
            Assert.Equal("wrong-passkey", (await _phone.PostAsync("/session/unlock", new { passkey = nonsense })).Problem);
        }

        Assert.False(await _phone.SeesPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
    }

    /// <summary>The browser tests unlock on such a computer. The tests here run as in production, with a domain of their own.</summary>
    [Theory]
    [InlineData("http://localhost:8080", true)]
    [InlineData("https://localhost:8443", true)]
    [InlineData("http://localhost.evil.example", false)]
    [InlineData("https://payzo.example", false)]
    [InlineData("null", false)]
    public void On_a_developers_own_computer_only_localhost_counts_on_any_port(string origin, bool isOurs)
    {
        var page = new PasskeyOriginValidationContext { HttpContext = new DefaultHttpContext(), Origin = origin, CrossOrigin = false };

        Assert.Equal(isOurs, new PasskeySettings { Domain = "localhost" }.IsOurs(page));
    }

    [Fact]
    public async Task A_new_passkey_has_to_be_complete_and_new_too()
    {
        foreach (var change in (Action<PasskeyMaker>[])
            [
                phone => phone.ChecksThePerson = false,
                phone => phone.Origin = "https://evil.example",
                phone => phone.Domain = "evil.example",
            ])
        {
            using var phone = new PasskeyMaker();
            change(phone);
            await _phone.ApproveAsync("addPasskey");
            var made = phone.Make(await _phone.AskAsync("/me/passkey/options", property: "new"));
            Assert.Equal("wrong-passkey", (await _phone.PostAsync("/me/passkey", new { passkey = made })).Problem);
        }

        // Somebody who knows what another person's phone calls its key can't take its place.
        var thief = new Browser(_copy.Http);
        await thief.SignUpWithNewNumberAsync();
        using var taken = new PasskeyMaker { Id = _faceId.Id };
        var madeByThief = taken.Make(await thief.AskAsync("/me/passkey/options", property: "new"));
        Assert.Equal("wrong-passkey", (await thief.PostAsync("/me/passkey", new { passkey = madeByThief })).Problem);
        Assert.False(await thief.IsAsync("hasPasskey"));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
    }

    [Fact]
    public async Task What_makes_a_passkey_works_once_and_for_one_person()
    {
        var other = new Browser(_copy.Http);
        await other.SignUpWithNewNumberAsync();
        using var phone = new PasskeyMaker();
        await _phone.ApproveAsync("addPasskey");
        var made = phone.Make(await _phone.AskAsync("/me/passkey/options", property: "new"));

        Assert.Equal("challenge-over", (await other.PostAsync("/me/passkey", new { passkey = made })).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.PostAsync("/me/passkey", new { passkey = made })).Status);
        Assert.Equal("challenge-over", (await _phone.PostAsync("/me/passkey", new { passkey = made })).Problem);
    }

    [Fact]
    public async Task While_the_PIN_is_locked_Face_ID_still_works()
    {
        for (var i = 0; i < 5; i++)
        {
            await _phone.UnlockAsync("999111");
        }

        Assert.Equal("too-many-pins", (await _phone.UnlockAsync()).Problem);
        _clock.Advance(FiveMinutes);

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
        Assert.True(await _phone.SeesPersonAsync());
        // That says nothing about the PIN, so its wait goes on.
        Assert.Equal("600", (await _phone.UnlockAsync()).RetryAfter);
    }

    [Fact]
    public async Task Turned_off_it_no_longer_opens_anything()
    {
        await _phone.ApproveAsync("removePasskey", _faceId);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SendAsync(HttpMethod.Delete, "/me/passkey")).Status);

        Assert.False(await _phone.IsAsync("hasPasskey"));
        Assert.Equal("no-passkey", (await _phone.PostAsync("/session/unlock/options")).Problem);
        Assert.Equal("no-passkey", (await _phone.PostAsync("/approvals/options", Approval("changePin"))).Problem);
        Assert.Equal("0", await PasskeysOfAsync(_number));
        // Again, because the answer got lost: that is done already, and needs nobody's approval.
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SendAsync(HttpMethod.Delete, "/me/passkey")).Status);
    }

    /// <summary>
    /// Phones of one owner can share a passkey, and so do Safari and the app on the same iPhone. The browser then refuses
    /// to make another one, and Payzo takes the one that is there.
    /// </summary>
    [Fact]
    public async Task Each_phone_turns_it_on_and_off_for_itself()
    {
        var other = await SignInOnAnotherPhoneAsync();
        Assert.False(await other.IsAsync("hasPasskey"));
        Assert.Equal("no-passkey", (await other.PostAsync("/session/unlock/options")).Problem);

        await UseExistingAsync(other);
        Assert.True(await other.IsAsync("hasPasskey"));
        Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync(_faceId)).Status);
        Assert.Equal("1", await PasskeysOfAsync(_number));

        await other.ApproveAsync("removePasskey");
        await other.SendAsync(HttpMethod.Delete, "/me/passkey");
        Assert.False(await other.IsAsync("hasPasskey"));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);

        // Nobody needs it once the last phone that used it has signed out.
        await _phone.SignOutAsync();
        Assert.Equal("0", await PasskeysOfAsync(_number));
    }

    /// <summary>The passkey still counts, because another phone uses it. This phone must not any more.</summary>
    [Fact]
    public async Task A_question_from_before_Face_ID_was_turned_off_can_no_longer_be_answered()
    {
        var other = await SignInOnAnotherPhoneAsync();
        await UseExistingAsync(other);
        var unlocking = _faceId.Use(await other.AskAsync("/session/unlock/options"));
        var approving = _faceId.Use(await other.AskAsync("/approvals/options", Approval("changePin")));

        await other.ApproveAsync("removePasskey");
        await other.SendAsync(HttpMethod.Delete, "/me/passkey");

        Assert.Equal("challenge-over", (await other.PostAsync("/session/unlock", new { passkey = unlocking })).Problem);
        Assert.Equal("challenge-over", (await other.PostAsync("/approvals", Approval("changePin", approving))).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(_faceId)).Status);
    }

    [Fact]
    public async Task Somebody_elses_passkey_cannot_be_taken_over_as_the_one_that_is_there()
    {
        var other = await SignInOnAnotherPhoneAsync();
        var thief = new Browser(_copy.Http);
        await thief.SignUpWithNewNumberAsync();
        using var thiefsFace = await thief.TurnOnFaceIdAsync();
        await other.ApproveAsync("addPasskey");
        var options = await other.AskAsync("/me/passkey/options", property: "existing");

        Assert.Equal("wrong-passkey", (await other.SendAsync(HttpMethod.Put, "/me/passkey", new { passkey = thiefsFace.Use(options) })).Problem);
        Assert.False(await other.IsAsync("hasPasskey"));
    }

    /// <summary>A new one takes the place of the old one, so nobody can fill the database with them.</summary>
    [Fact]
    public async Task A_phone_has_one_passkey()
    {
        using var next = new PasskeyMaker();
        await _phone.ApproveAsync("addPasskey");
        await _phone.TurnOnFaceIdAsync(next);

        Assert.Equal("1", await PasskeysOfAsync(_number));
        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(_faceId)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(next)).Status);
    }

    /// <summary>
    /// Somebody who can write to the database, as the owner of its tables, has a passkey of their own there and holds this
    /// person's locked phone. They plant a row, copy one, or change one. None of it opens the phone.
    /// </summary>
    [Theory]
    [InlineData("planted", """
        insert into accounts.passkeys (id, customer_id, credential_hash, data)
        select '{new}', '{theirs}', credential_hash || 'x', data from accounts.passkeys where customer_id = '{mine}'
        """)]
    [InlineData("planted, with the id that its text was made for", """
        with moved as (delete from accounts.passkeys where customer_id = '{mine}' returning *)
        insert into accounts.passkeys (id, customer_id, credential_hash, data) select id, '{theirs}', credential_hash, data from moved
        """)]
    [InlineData("copied over the person's own", """
        delete from accounts.passkeys where customer_id = '{mine}';
        update accounts.passkeys set data = '{myData}', credential_hash = '{myHash}' where customer_id = '{theirs}'
        """)]
    [InlineData("given to the person", "update accounts.passkeys set customer_id = '{theirs}' where customer_id = '{mine}'")]
    [InlineData("in plain text", """
        delete from accounts.passkeys where customer_id = '{mine}';
        update accounts.passkeys set data = '{plain}', credential_hash = '{myHash}' where customer_id = '{theirs}'
        """)]
    public async Task Whoever_writes_to_the_database_cannot_add_their_own_face(string how, string change)
    {
        Assert.NotEmpty(how);
        var attacker = new Browser(_copy.Http);
        var mine = await server.IdOfAsync(await attacker.SignUpWithNewNumberAsync());
        using var myFace = await attacker.TurnOnFaceIdAsync();
        var theirs = await server.IdOfAsync(_number);
        myFace.SaysItBelongsTo = $"{theirs}";
        _clock.Advance(FiveMinutes);
        var myRow = $"from accounts.passkeys where customer_id = '{mine}'";
        var plain = JsonSerializer.Serialize(new { CredentialId = myFace.Id, PublicKey = myFace.PublicPoint, SignCount = 0 });

        await server.AskAsync(change
            .Replace("{myData}", await server.AskAsync($"select data {myRow}"), StringComparison.Ordinal)
            .Replace("{myHash}", await server.AskAsync($"select credential_hash {myRow}"), StringComparison.Ordinal)
            .Replace("{plain}", plain, StringComparison.Ordinal)
            .Replace("{new}", $"{Guid.CreateVersion7()}", StringComparison.Ordinal)
            .Replace("{mine}", $"{mine}", StringComparison.Ordinal)
            .Replace("{theirs}", $"{theirs}", StringComparison.Ordinal));

        Assert.NotEqual("0", await server.AskAsync($"select count(*) from accounts.passkeys where customer_id = '{theirs}'"));
        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(myFace)).Problem);
        Assert.False(await _phone.SeesPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status); // such a row is in nobody's way
    }

    [Fact]
    public async Task A_changed_row_counts_for_nothing_and_leaves_the_others_alone()
    {
        var other = await SignInOnAnotherPhoneAsync();
        await other.ApproveAsync("addPasskey");
        using var othersFace = await other.TurnOnFaceIdAsync();
        var id = await server.IdOfAsync(_number);
        Assert.Equal("2", await PasskeysOfAsync(_number));

        // One letter in the middle, where the encrypted text is.
        await server.AskAsync(
            $"""
            update accounts.passkeys p set data = overlay(data placing (case when substr(data, 200, 1) = 'A' then 'B' else 'A' end) from 200 for 1)
            from accounts.sessions s where s.passkey_id = p.id and s.customer_id = '{id}'
              and s.id = (select min(id::text)::uuid from accounts.sessions where customer_id = '{id}')
            """);

        Assert.Equal("wrong-passkey", (await _phone.UnlockAsync(_faceId)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync(othersFace)).Status);
    }

    [Fact]
    public async Task A_stolen_database_says_nothing_about_a_passkey()
    {
        var row = await server.AskAsync($"select to_jsonb(p)::text from accounts.passkeys p where customer_id = '{await server.IdOfAsync(_number)}'");
        var data = JsonElement.Parse(row).GetProperty("data").GetString()!;
        byte[] kept = [.. Encoding.UTF8.GetBytes(row), .. System.Buffers.Text.Base64Url.DecodeFromChars(data)];

        foreach (var secret in (byte[][])[_faceId.Id, _faceId.PublicPoint, Encoding.UTF8.GetBytes(_faceId.IdText), Encoding.UTF8.GetBytes(Convert.ToBase64String(_faceId.PublicPoint))])
        {
            Assert.Equal(-1, kept.AsSpan().IndexOf(secret));
        }
    }

    private async Task<Browser> SignInOnAnotherPhoneAsync()
    {
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        Assert.Equal(HttpStatusCode.NoContent, (await other.SignInAsync()).Status);
        return other;
    }

    /// <summary>Turns Face ID on where the phone has this passkey already.</summary>
    private async Task UseExistingAsync(Browser phone)
    {
        await phone.ApproveAsync("addPasskey");
        var options = await phone.AskAsync("/me/passkey/options", property: "existing");
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Put, "/me/passkey", new { passkey = _faceId.Use(options) })).Status);
    }

    private async Task<string> PasskeysOfAsync(string number) =>
        await server.AskAsync($"select count(*) from accounts.passkeys where customer_id = '{await server.IdOfAsync(number)}'");

    private static Dictionary<string, object> Approval(string what, object? passkey = null)
    {
        var body = new Dictionary<string, object> { ["for"] = what };
        if (passkey is not null)
        {
            body["passkey"] = passkey;
        }

        return body;
    }
}
