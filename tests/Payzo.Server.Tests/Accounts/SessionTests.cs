using System.Globalization;
using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Staying signed in, signing out, and what a copied cookie is worth afterwards. Whether the app is locked is another
/// question: see <see cref="LockTests"/>.
/// </summary>
public sealed class SessionTests(PayzoServer server) : IAsyncLifetime
{
    private readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
    private FakeTimeProvider _clock = null!;
    private PayzoServer.RunningServer _copy = null!;
    private Browser _phone = null!;
    private string _number = null!;

    public async ValueTask InitializeAsync()
    {
        _clock = new(_start);
        _copy = server.Start(_clock);
        _phone = new Browser(_copy.Http);
        _number = await _phone.SignUpWithNewNumberAsync();
    }

    public ValueTask DisposeAsync() => _copy.DisposeAsync();

    [Fact]
    public async Task No_script_and_no_other_site_gets_the_cookie()
    {
        var phone = new Browser(_copy.Http);
        await phone.ProveAsync(_number);
        var signedIn = await phone.SignInAsync();

        var cookie = Assert.Single(signedIn.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(Browser.SessionCookie, StringComparison.Ordinal))
            .Split("; ");
        Assert.StartsWith("__Host-Http-payzo-session=", cookie[0], StringComparison.Ordinal);
        var expires = Assert.Single(cookie, part => part.StartsWith("expires=", StringComparison.Ordinal));
        Assert.Equal(["httponly", "path=/", "samesite=strict", "secure"], cookie[1..].Except([expires]).Order());
        Assert.Equal(_start.AddDays(90), DateTimeOffset.Parse(expires[8..], CultureInfo.InvariantCulture), TimeSpan.FromSeconds(1));
        Assert.Equal("", signedIn.Text);
    }

    [Fact]
    public async Task Signing_out_counts_at_once_on_every_copy_of_the_server()
    {
        var copied = _phone.Copy();
        var copiedElsewhere = _phone.Copy(server.Http);
        Assert.True(await IsSignedInAsync(copiedElsewhere));

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SignOutAsync()).Status);

        Assert.False(_phone.Cookies.ContainsKey(Browser.SessionCookie));
        Assert.False(await IsSignedInAsync(copied));
        Assert.False(await IsSignedInAsync(copiedElsewhere));
    }

    /// <summary>The app asks this whenever it opens, so having no session is a normal answer and not an error.</summary>
    [Fact]
    public async Task Anybody_can_ask_whether_they_are_signed_in()
    {
        var copied = _phone.Copy();
        Assert.False(await IsSignedInAsync(new Browser(_copy.Http)));
        Assert.True(await IsSignedInAsync(_phone));

        await _phone.SignOutAsync();

        Assert.False(await IsSignedInAsync(_phone));
        Assert.False(await IsSignedInAsync(copied));
    }

    [Fact]
    public async Task Signing_out_ends_only_this_phones_session()
    {
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync();

        await other.SignOutAsync();

        Assert.False(await IsSignedInAsync(other));
        Assert.True(await IsSignedInAsync(_phone));
    }

    /// <summary>
    /// An app on an iPhone's home screen starts with a copy of Safari's cookies. It signs in for itself, and is a phone
    /// of its own from then on.
    /// </summary>
    [Fact]
    public async Task Signing_in_with_the_cookie_of_another_session_leaves_that_one_alone()
    {
        var installed = _phone.Copy();
        await installed.ProveAsync(_number);
        await installed.SignInAsync();
        Assert.NotEqual(_phone.Cookies[Browser.SessionCookie], installed.Cookies[Browser.SessionCookie]);

        await installed.SignOutAsync();

        Assert.False(await IsSignedInAsync(installed));
        Assert.True(await IsSignedInAsync(_phone));
    }

    [Fact]
    public async Task Whoever_signs_in_gets_a_new_key_and_the_one_from_a_lost_answer_is_worth_nothing()
    {
        var phone = new Browser(_copy.Http);
        await phone.ProveAsync(_number);
        var again = phone.Copy();
        await phone.SignInAsync(); // the answer gets lost

        Assert.Equal(HttpStatusCode.NoContent, (await again.SignInAsync()).Status);

        Assert.True(await IsSignedInAsync(again));
        Assert.False(await IsSignedInAsync(phone));
    }

    [Fact]
    public async Task A_phone_that_is_not_used_for_30_days_is_signed_out()
    {
        for (var month = 0; month < 2; month++)
        {
            _clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
            Assert.True(await IsSignedInAsync(_phone));
        }

        _clock.Advance(TimeSpan.FromDays(30));
        Assert.False(await IsSignedInAsync(_phone));
    }

    /// <summary>Each use would be a lot to write down, so a use within an hour of the last one doesn't count.</summary>
    [Fact]
    public async Task Days_without_use_are_counted_from_the_last_use_give_or_take_an_hour()
    {
        _clock.Advance(TimeSpan.FromHours(1));
        await IsSignedInAsync(_phone);
        _clock.Advance(TimeSpan.FromMinutes(59));
        await IsSignedInAsync(_phone);

        _clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(60));
        Assert.True(await IsSignedInAsync(_phone));
        _clock.Advance(TimeSpan.FromDays(30));
        Assert.False(await IsSignedInAsync(_phone));
    }

    [Fact]
    public async Task After_90_days_every_phone_signs_in_again()
    {
        for (var day = 1; day < 90; day++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            Assert.True(await IsSignedInAsync(_phone));
        }

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.False(await IsSignedInAsync(_phone));
    }

    [Fact]
    public async Task Both_times_are_settings()
    {
        await using var strict = server.Start(_clock, ("Sessions:Unused", "2.00:00:00"), ("Sessions:Longest", "3.00:00:00"));
        var phone = new Browser(strict.Http);
        var busyPhone = new Browser(strict.Http);
        await phone.SignUpWithNewNumberAsync();
        await busyPhone.SignUpWithNewNumberAsync();

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.True(await IsSignedInAsync(busyPhone));
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal((false, true), (await IsSignedInAsync(phone), await IsSignedInAsync(busyPhone)));
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.False(await IsSignedInAsync(busyPhone));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("CfDJ8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")] // begins like a real one
    [InlineData(null)] // of a phone whose letters were changed
    public async Task A_made_up_cookie_is_refused(string? cookie)
    {
        var real = _phone.Cookies[Browser.SessionCookie];
        var stranger = new Browser(_copy.Http);
        stranger.Cookies[Browser.SessionCookie] = cookie ?? $"{real[..^9]}{(real[^9] == 'A' ? 'B' : 'A')}{real[^8..]}";

        var answer = await stranger.GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, answer.Status);
        Assert.Equal("Cookie", Assert.Single(answer.Headers.GetValues("WWW-Authenticate")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.SignOutAsync()).Status);
        Assert.False((await stranger.GetAsync("/session")).Body.GetProperty("isSignedIn").GetBoolean());
    }

    /// <summary>
    /// Somebody who can write to the database, but doesn't have the server's keys, is signed in to an account of their
    /// own. None of these changes makes their cookie sign them in as somebody else.
    /// </summary>
    [Theory]
    [InlineData("update accounts.sessions set customer_id = '{theirs}' where customer_id = '{mine}'")]
    [InlineData("update accounts.sessions set ticket = (select ticket from accounts.sessions where customer_id = '{theirs}') where customer_id = '{mine}'")]
    [InlineData("""
        update accounts.sessions set ticket = (select ticket from accounts.sessions where customer_id = '{theirs}'), customer_id = '{theirs}'
        where customer_id = '{mine}'
        """)]
    [InlineData("""
        delete from accounts.sessions where customer_id = '{mine}';
        update accounts.sessions set key_hash = '{myKeyHash}' where customer_id = '{theirs}'
        """)]
    public async Task Whoever_writes_to_the_database_cannot_sign_in_as_somebody_else(string change)
    {
        var attacker = new Browser(_copy.Http);
        var mine = await server.IdOfAsync(await attacker.SignUpWithNewNumberAsync());
        var theirs = await server.IdOfAsync(_number);
        Assert.True(await IsSignedInAsync(attacker));

        var myKeyHash = await server.AskAsync($"select key_hash from accounts.sessions where customer_id = '{mine}'");
        await server.AskAsync(change
            .Replace("{mine}", $"{mine}", StringComparison.Ordinal)
            .Replace("{theirs}", $"{theirs}", StringComparison.Ordinal)
            .Replace("{myKeyHash}", myKeyHash, StringComparison.Ordinal));

        Assert.Equal("1", await server.AskAsync($"select count(*) from accounts.sessions where key_hash = '{myKeyHash}'"));
        Assert.False(await IsSignedInAsync(attacker));
    }

    [Fact]
    public async Task Whoever_writes_to_the_database_cannot_make_a_session_last_longer()
    {
        _clock.Advance(TimeSpan.FromDays(30));

        var id = await server.IdOfAsync(_number);
        Assert.Equal($"{id}", await server.AskAsync(
            $"""
            update accounts.sessions set signed_in_at = '{_clock.GetUtcNow():O}', last_used_at = '{_clock.GetUtcNow():O}'
            where customer_id = '{id}' returning customer_id
            """));

        Assert.False(await IsSignedInAsync(_phone));
    }

    /// <summary>
    /// Asks for something that needs the session. A locked phone gets nothing about the person, but isn't signed out.
    /// </summary>
    private static async Task<bool> IsSignedInAsync(Browser phone)
    {
        var me = await phone.GetAsync("/me");
        var isSignedIn = me.Status == HttpStatusCode.OK || me.Problem == "locked";
        if (!isSignedIn)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, me.Status);
        }

        var session = await phone.GetAsync("/session");
        Assert.Equal((HttpStatusCode.OK, isSignedIn), (session.Status, session.Body.GetProperty("isSignedIn").GetBoolean()));
        return isSignedIn;
    }
}
