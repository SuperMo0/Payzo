using System.Globalization;
using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// After five minutes without use, the server tells nobody anything until the person unlocks. These phones are "modified
/// apps": they send whatever they like, and never look at a lock screen.
/// </summary>
public sealed class LockTests(PayzoServer server) : IAsyncLifetime
{
    private static readonly TimeSpan Moment = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FiveMinutes = TimeSpan.FromMinutes(5);

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private PayzoServer.RunningServer _copy = null!;
    private PayzoServer.RunningServer _otherCopy = null!;
    private Browser _phone = null!;
    private string _number = null!;

    public async ValueTask InitializeAsync()
    {
        _copy = server.Start(_clock);
        _otherCopy = server.Start(_clock);
        _phone = new Browser(_copy.Http);
        _number = await _phone.SignUpWithNewNumberAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _copy.DisposeAsync();
        await _otherCopy.DisposeAsync();
    }

    [Fact]
    public async Task After_five_minutes_without_use_both_copies_of_the_server_refuse_until_the_person_unlocks()
    {
        Browser[] phones = [_phone, _phone.Copy(_otherCopy.Http)];
        _clock.Advance(FiveMinutes - Moment);
        Assert.All(await Task.WhenAll(phones.Select(phone => phone.SeesPersonAsync())), Assert.True);

        _clock.Advance(Moment);

        foreach (var phone in phones)
        {
            var refused = await phone.GetAsync("/me");
            Assert.Equal((HttpStatusCode.Forbidden, "locked"), (refused.Status, refused.Problem));
            Assert.Equal((true, true), (await phone.IsAsync("isSignedIn"), await phone.IsAsync("isLocked")));
        }

        // Unlocked with one copy, it is unlocked for the other too.
        Assert.Equal(HttpStatusCode.NoContent, (await phones[0].UnlockAsync()).Status);
        foreach (var phone in phones)
        {
            Assert.True(await phone.SeesPersonAsync());
            Assert.False(await phone.IsAsync("isLocked"));
        }

        _clock.Advance(FiveMinutes);
        Assert.False(await _phone.SeesPersonAsync());
    }

    [Fact]
    public async Task Whoever_uses_the_app_is_not_interrupted()
    {
        for (var i = 0; i < 4; i++)
        {
            _clock.Advance(FiveMinutes - Moment);
            Assert.Equal(HttpStatusCode.NoContent, (await _phone.TouchAsync()).Status);
        }

        Assert.True(await _phone.SeesPersonAsync());
        _clock.Advance(FiveMinutes);
        Assert.False(await _phone.SeesPersonAsync());
    }

    /// <summary>
    /// An open app also asks by itself, for example when its connection is back, or while it waits for a payment. If that
    /// counted as use, a phone left on a table would never lock.
    /// </summary>
    [Fact]
    public async Task What_the_app_asks_by_itself_is_no_use()
    {
        for (var i = 0; i < 9; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            Assert.True(await _phone.SeesPersonAsync());
            Assert.False(await _phone.IsAsync("isLocked"));
        }

        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(await _phone.SeesPersonAsync());
    }

    /// <summary>Also when a tap arrives a moment too late, or at the other copy of the server.</summary>
    [Theory]
    [InlineData("00:04:59", true)]
    [InlineData("00:05:00", false)]
    [InlineData("00:05:01", false)]
    [InlineData("12:00:00", false)]
    public async Task Saying_that_somebody_uses_the_app_keeps_it_open_but_never_opens_it(string later, bool isOpen)
    {
        _clock.Advance(TimeSpan.Parse(later, CultureInfo.InvariantCulture));

        Assert.Equal(isOpen ? null : "locked", (await _phone.Copy(_otherCopy.Http).TouchAsync()).Problem);
        Assert.Equal(isOpen ? null : "locked", (await _phone.TouchAsync()).Problem);

        _clock.Advance(Moment);
        Assert.Equal((isOpen, isOpen), (await _phone.SeesPersonAsync(), await _phone.Copy(_otherCopy.Http).SeesPersonAsync()));
    }

    /// <summary>
    /// One copy of the server has a clock that is an hour ahead. What it writes down must not keep a phone open for that
    /// hour. A second more or less between two copies is normal.
    /// </summary>
    [Theory]
    [InlineData(60, true)]
    [InlineData(61, false)]
    [InlineData(3600, false)]
    public async Task A_time_of_last_use_that_is_still_to_come_opens_nothing(int secondsAhead, bool isOpen)
    {
        var ahead = new FakeTimeProvider(_clock.GetUtcNow() + TimeSpan.FromSeconds(secondsAhead));
        await using var copy = server.Start(ahead);

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.Copy(copy.Http).UnlockAsync()).Status);

        Assert.Equal(isOpen, await _phone.SeesPersonAsync());
    }

    [Fact]
    public async Task Each_phone_has_a_lock_of_its_own()
    {
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync();
        _clock.Advance(FiveMinutes - Moment);
        await other.TouchAsync();
        _clock.Advance(Moment);

        Assert.Equal((false, true), (await _phone.SeesPersonAsync(), await other.SeesPersonAsync()));
        await _phone.UnlockAsync();
        _clock.Advance(FiveMinutes - Moment);
        Assert.Equal((true, false), (await _phone.SeesPersonAsync(), await other.SeesPersonAsync()));
    }

    [Fact]
    public async Task A_locked_phone_can_still_be_signed_out()
    {
        _clock.Advance(FiveMinutes);

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SignOutAsync()).Status);

        Assert.False(await _phone.IsAsync("isSignedIn"));
    }

    [Fact]
    public async Task Nobody_unlocks_without_a_session_or_with_a_wrong_PIN()
    {
        _clock.Advance(FiveMinutes);

        Assert.Equal(HttpStatusCode.Unauthorized, (await new Browser(_copy.Http).UnlockAsync()).Status);
        Assert.Equal("wrong-pin", (await _phone.UnlockAsync("999111")).Problem);
        Assert.False(await _phone.SeesPersonAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "pin": null, "passkey": null }""")]
    [InlineData("""{ "pin": "48151" }""")]
    [InlineData("""{ "pin": "48151a" }""")]
    [InlineData("""{ "pin": "481516", "passkey": {} }""")]
    public async Task Exactly_one_proof_unlocks(string body)
    {
        _clock.Advance(FiveMinutes);
        using var content = new StringContent(body, new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsync("/session/unlock", content)).Status);

        Assert.False(await _phone.SeesPersonAsync());
    }

    /// <summary>Two phones, two copies of the server, all at the same moment: there are still only five tries.</summary>
    [Fact]
    public async Task Five_wrong_PINs_lock_the_PIN_wherever_they_were_typed()
    {
        var other = new Browser(_otherCopy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync();
        _clock.Advance(FiveMinutes);

        // Two at most are from the other phone. So most are always from the first one, and that is the one that pays for it
        // (PaymentLockTests).
        var guesses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => (i % 10 == 0 ? other : _phone).Copy(i % 4 < 2 ? _copy.Http : _otherCopy.Http).UnlockAsync("999111")));

        Assert.Equal(5, guesses.Count(guess => guess.Problem == "wrong-pin"));
        Assert.Equal(15, guesses.Count(guess => guess.Problem == "too-many-pins"));
        // Even the right one has to wait now, on every phone and also for signing in.
        foreach (var phone in (Browser[])[_phone, other])
        {
            var early = await phone.UnlockAsync();
            Assert.Equal((HttpStatusCode.TooManyRequests, "too-many-pins", "900"), (early.Status, early.Problem, early.RetryAfter));
            Assert.False(await phone.SeesPersonAsync());
        }

        var third = new Browser(_copy.Http);
        await third.ProveAsync(_number);
        Assert.Equal("900", (await third.SignInAsync()).RetryAfter);

        // After that, each wrong one doubles the wait, and the right one gives all five tries back. It is somebody who signs in,
        // because a phone where all five were typed makes only itself wait (PaymentLockTests).
        _clock.Advance(TimeSpan.FromMinutes(15));
        third = new Browser(_copy.Http);
        await third.ProveAsync(_number);
        Assert.Equal("wrong-pin", (await third.SignInAsync("999111")).Problem);
        Assert.Equal("1800", (await other.UnlockAsync()).RetryAfter);
        _clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync()).Status);
        _clock.Advance(TimeSpan.FromMinutes(1));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("wrong-pin", (await other.UnlockAsync("999111")).Problem);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await other.UnlockAsync()).Status);
    }

    [Fact]
    public async Task Wrong_PINs_count_together_whether_they_were_for_signing_in_unlocking_or_approving()
    {
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);

        Assert.Equal("wrong-pin", (await other.SignInAsync("999111")).Problem);
        Assert.Equal("wrong-pin", (await _phone.ApproveAsync("changePin", "999111")).Problem);
        Assert.Equal("wrong-pin", (await _phone.UnlockAsync("999111")).Problem);
        Assert.Equal("wrong-pin", (await _phone.ApproveAsync("removePasskey", "999111")).Problem);
        Assert.Equal("wrong-pin", (await other.SignInAsync("999111")).Problem);

        Assert.Equal("too-many-pins", (await _phone.UnlockAsync()).Problem);
        // Most of them were typed on this phone. So waiting isn't enough to approve something here (PaymentLockTests).
        Assert.Equal("sign-in-again", (await _phone.ApproveAsync("changePin")).Problem);
        Assert.Equal("too-many-pins", (await other.SignInAsync()).Problem);

        // From now on only the three from this phone count here, so there is one more after the next one.
        _clock.Advance(TimeSpan.FromMinutes(15));
        var wrong = await _phone.UnlockAsync("999111");
        Assert.Equal(("wrong-pin", 1), (wrong.Problem, wrong.Body.GetProperty("triesLeft").GetInt32()));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
    }

    /// <summary>
    /// Somebody who can write to the database, but doesn't have the server's keys, holds a phone that is locked. Another
    /// phone of the same person, and one of their own, were used a moment ago.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("'{now}'")]
    [InlineData("(select active_at from accounts.sessions where customer_id = '{theirs}' and id <> '{session}')")]
    [InlineData("(select active_at from accounts.sessions where customer_id = '{mine}')")]
    [InlineData("(select ticket from accounts.sessions where id = '{session}')")]
    public async Task Whoever_writes_to_the_database_cannot_unlock_a_phone(string activeAt)
    {
        var theirs = await server.IdOfAsync(_number);
        var session = await server.AskAsync($"select id from accounts.sessions where customer_id = '{theirs}'");
        _clock.Advance(FiveMinutes);
        var otherPhone = new Browser(_copy.Http);
        await otherPhone.ProveAsync(_number);
        await otherPhone.SignInAsync();
        var attacker = new Browser(_copy.Http);
        var mine = await server.IdOfAsync(await attacker.SignUpWithNewNumberAsync());

        Assert.Equal("1", await server.AskAsync(
            $"with changed as (update accounts.sessions set active_at = {activeAt} where id = '{{session}}' returning 1) select count(*) from changed"
                .Replace("{now}", _clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{session}", session, StringComparison.Ordinal)
                .Replace("{theirs}", $"{theirs}", StringComparison.Ordinal)
                .Replace("{mine}", $"{mine}", StringComparison.Ordinal)));

        Assert.Equal("locked", (await _phone.GetAsync("/me")).Problem);
        Assert.Equal((true, true), (await otherPhone.SeesPersonAsync(), await attacker.SeesPersonAsync()));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status); // the PIN repairs it
        Assert.True(await _phone.SeesPersonAsync());
    }
}
