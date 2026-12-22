using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>Staying signed in, signing out, and what a thief can do with a stolen token.</summary>
public sealed class SessionTests(PayzoServer server) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private PayzoServer.RunningServer _copy = null!;
    private Browser _phone = null!;

    public async ValueTask InitializeAsync()
    {
        _copy = server.Start(_clock);
        _phone = new Browser(_copy.Http);
        await _phone.SignUpWithNewNumberAsync();
    }

    public ValueTask DisposeAsync() => _copy.DisposeAsync();

    [Fact]
    public async Task Access_lasts_five_minutes()
    {
        _clock.Advance(TimeSpan.FromSeconds(299));
        Assert.True(await CanUseAsync(_phone));

        _clock.Advance(TimeSpan.FromSeconds(1));
        var refused = await _phone.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.Status);
        Assert.StartsWith("Bearer", Assert.Single(refused.Headers.GetValues("WWW-Authenticate")), StringComparison.Ordinal);

        var renewed = await _phone.RenewAsync();
        Assert.Equal(300, renewed.Body.GetProperty("session").GetProperty("expiresInSeconds").GetInt32());
        Assert.True(await CanUseAsync(_phone));
    }

    [Fact]
    public async Task The_longer_lived_token_changes_on_every_use_and_scripts_cannot_read_it()
    {
        var first = _phone.Cookies[Browser.SessionCookie];

        var renewed = await _phone.RenewAsync();

        Assert.NotEqual(first, _phone.Cookies[Browser.SessionCookie]);
        var cookie = Assert.Single(renewed.Headers.GetValues("Set-Cookie")).ToLowerInvariant().Split("; ");
        Assert.StartsWith("__host-payzo-session=", cookie[0], StringComparison.Ordinal);
        Assert.Equal(["httponly", "max-age=2592000", "path=/", "samesite=strict", "secure"], cookie[1..].Order());
        Assert.DoesNotContain(_phone.Cookies[Browser.SessionCookie], renewed.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_thief_who_uses_an_old_token_signs_the_phone_out()
    {
        var thief = _phone.Copy();
        await _phone.RenewAsync();
        await _phone.RenewAsync(); // with the new token, so the first one is old now
        _clock.Advance(TimeSpan.FromSeconds(16));

        var stolen = await thief.RenewAsync();

        Assert.Equal((HttpStatusCode.Unauthorized, "signed-out"), (stolen.Status, stolen.Problem));
        Assert.False(thief.Cookies.ContainsKey(Browser.SessionCookie));
        Assert.False(await CanUseAsync(_phone)); // at once, not after five minutes
        Assert.Equal("signed-out", (await _phone.RenewAsync()).Problem);
    }

    [Fact]
    public async Task A_thief_who_is_faster_than_the_owner_is_noticed_too()
    {
        var thief = _phone.Copy();
        await thief.RenewAsync();
        await thief.RenewAsync();
        _clock.Advance(TimeSpan.FromSeconds(16));

        Assert.Equal("signed-out", (await _phone.RenewAsync()).Problem);
        Assert.Equal("signed-out", (await thief.RenewAsync()).Problem);
        Assert.False(await CanUseAsync(thief));
    }

    [Fact]
    public async Task A_thief_and_the_owner_who_renew_the_same_token_are_noticed_the_next_time()
    {
        var thief = _phone.Copy();
        await thief.RenewAsync();
        await _phone.RenewAsync();

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.OK, (await _phone.RenewAsync()).Status);
        _clock.Advance(TimeSpan.FromSeconds(16));

        Assert.Equal("signed-out", (await thief.RenewAsync()).Problem);
        Assert.Equal("signed-out", (await _phone.RenewAsync()).Problem);
    }

    [Fact]
    public async Task Only_the_phone_with_the_stolen_token_is_signed_out()
    {
        var number = Browser.NewNumber();
        var one = new Browser(_copy.Http);
        await one.ProveAsync(number);
        await one.SignUpAsync();
        var other = new Browser(_copy.Http);
        await other.ProveAsync(number);
        await other.SignInAsync();

        var thief = one.Copy();
        await one.RenewAsync();
        await one.RenewAsync();
        _clock.Advance(TimeSpan.FromSeconds(16));
        await thief.RenewAsync();

        Assert.False(await CanUseAsync(one));
        Assert.True(await CanUseAsync(other));
        Assert.Equal(HttpStatusCode.OK, (await other.RenewAsync()).Status);
    }

    [Fact]
    public async Task A_phone_whose_answer_got_lost_stays_signed_in_even_a_day_later()
    {
        var beforeTheAnswer = _phone.Copy();
        await _phone.RenewAsync(); // the answer never arrives
        _clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(HttpStatusCode.OK, (await beforeTheAnswer.RenewAsync()).Status);
        Assert.True(await CanUseAsync(beforeTheAnswer));
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.OK, (await beforeTheAnswer.RenewAsync()).Status);
    }

    [Fact]
    public async Task Many_tabs_that_renew_at_the_same_moment_stay_signed_in()
    {
        for (var round = 0; round < 5; round++)
        {
            var tabs = Enumerable.Range(0, 8).Select(_ => _phone.Copy()).ToArray();
            var answers = await Task.WhenAll(tabs.Select(tab => tab.RenewAsync()));

            Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.Status));
            Assert.All(await Task.WhenAll(tabs.Select(CanUseAsync)), Assert.True);
            _phone = tabs[Random.Shared.Next(tabs.Length)]; // they share their cookies: the last answer stays
            _clock.Advance(TimeSpan.FromMinutes(5));
        }
    }

    [Fact]
    public async Task A_request_that_was_on_its_way_when_a_newer_token_was_used_is_no_thief()
    {
        var onItsWay = _phone.Copy();
        await _phone.RenewAsync();
        await _phone.RenewAsync();
        _clock.Advance(TimeSpan.FromSeconds(14));

        Assert.Equal(HttpStatusCode.OK, (await onItsWay.RenewAsync()).Status);
        Assert.True(await CanUseAsync(_phone));
    }

    [Fact]
    public async Task Signing_out_counts_on_the_server_and_at_once()
    {
        var before = _phone.Copy();

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SendAsync(HttpMethod.Delete, "/session")).Status);

        Assert.False(_phone.Cookies.ContainsKey(Browser.SessionCookie));
        Assert.False(await CanUseAsync(before));
        Assert.Equal("signed-out", (await before.RenewAsync()).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.SendAsync(HttpMethod.Delete, "/session")).Status);
    }

    [Fact]
    public async Task Somebody_who_only_knows_the_ids_in_a_token_cannot_sign_the_phone_out_or_use_it()
    {
        var parts = _phone.Cookies[Browser.SessionCookie].Split('.');
        var stranger = new Browser(_copy.Http);
        stranger.Cookies[Browser.SessionCookie] = $"{parts[0]}.{parts[1]}.{WebEncoders.Base64UrlEncode(new byte[32])}";

        await stranger.SendAsync(HttpMethod.Delete, "/session");

        Assert.Null(stranger.AccessToken);
        Assert.True(await CanUseAsync(_phone));
    }

    [Fact]
    public async Task A_phone_that_is_not_used_for_30_days_is_signed_out()
    {
        _clock.Advance(TimeSpan.FromDays(29));
        Assert.Equal(HttpStatusCode.OK, (await _phone.RenewAsync()).Status);
        _clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal("signed-out", (await _phone.RenewAsync()).Problem);
    }

    [Fact]
    public async Task After_90_days_every_phone_signs_in_again()
    {
        for (var day = 0; day < 80; day += 20)
        {
            _clock.Advance(TimeSpan.FromDays(20));
            var renewed = await _phone.RenewAsync();
            Assert.Equal(HttpStatusCode.OK, renewed.Status);
            var cookie = Assert.Single(renewed.Headers.GetValues("Set-Cookie"));
            var days = int.Parse(cookie.Split("max-age=")[1].Split(';')[0], CultureInfo.InvariantCulture) / 86400.0;
            Assert.Equal(day < 60 ? 30 : 10, days, tolerance: 0.001);
        }

        _clock.Advance(TimeSpan.FromDays(10));
        Assert.Equal("signed-out", (await _phone.RenewAsync()).Problem);
    }

    [Fact]
    public async Task With_nobody_signed_in_there_is_no_session_and_no_error()
    {
        var answer = await new Browser(_copy.Http).RenewAsync();

        Assert.Equal((HttpStatusCode.OK, """{"session":null}"""), (answer.Status, answer.Text));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("a.b.c")]
    [InlineData("0197a5f0000070008000000000000000.0197a5f0000070008000000000000000.x")]
    public async Task A_made_up_token_is_refused(string token)
    {
        var stranger = new Browser(_copy.Http);
        stranger.Cookies[Browser.SessionCookie] = token;

        Assert.Equal("signed-out", (await stranger.RenewAsync()).Problem);
    }

    [Fact]
    public async Task An_access_token_that_somebody_changed_or_made_is_refused()
    {
        var other = new Browser(_copy.Http);
        await other.SignUpWithNewNumberAsync();
        var mine = _phone.AccessToken!.Split('.');
        var theirs = other.AccessToken!.Split('.');
        var noAlgorithm = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"at+jwt"}"""));

        foreach (var token in (string[])["", "nonsense", $"{mine[0]}.{theirs[1]}.{mine[2]}", $"{noAlgorithm}.{theirs[1]}."])
        {
            Assert.False(await CanUseAsync(new(_copy.Http) { AccessToken = token }));
        }
    }

    [Fact]
    public async Task Tokens_say_nothing_about_the_person()
    {
        var token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(_phone.AccessToken!.Split('.')[1]));
        using var claims = JsonDocument.Parse(token);

        Assert.Equal(
            ["aud", "exp", "iat", "iss", "nbf", "sid", "sub"],
            claims.RootElement.EnumerateObject().Select(claim => claim.Name).Order());
    }

    private static async Task<bool> CanUseAsync(Browser phone) => (await phone.GetAsync("/me")).Status == HttpStatusCode.OK;
}
