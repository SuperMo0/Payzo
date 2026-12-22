using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace Payzo.Server.Tests.Accounts;

/// <summary>
/// Changing the PIN, and turning Face ID on or off, need a fresh approval: whoever picks up an unlocked phone must not be
/// able to make it theirs.
/// </summary>
public sealed class ApprovalTests(PayzoServer server) : IAsyncLifetime
{
    private const string NewPin = "730264";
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
    }

    public ValueTask DisposeAsync()
    {
        _faceId.Dispose();
        return _copy.DisposeAsync();
    }

    [Fact]
    public async Task Without_an_approval_nothing_about_getting_in_changes()
    {
        await _phone.TurnOnFaceIdAsync(_faceId);

        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), Refusal(await ChangePinAsync(_phone)));
        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), Refusal(await _phone.PostAsync("/me/passkey/options")));
        Assert.Equal((HttpStatusCode.Forbidden, "approval-needed"), Refusal(await _phone.SendAsync(HttpMethod.Delete, "/me/passkey")));

        Assert.True(await _phone.IsAsync("hasPasskey"));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status); // the same PIN
    }

    [Fact]
    public async Task An_approval_is_for_one_thing_on_one_phone_once_and_for_five_minutes()
    {
        await _phone.TurnOnFaceIdAsync(_faceId);
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync();

        // One thing, on one phone.
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.ApproveAsync("removePasskey")).Status);
        Assert.Equal("approval-needed", (await ChangePinAsync(_phone)).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.ApproveAsync("changePin")).Status);
        Assert.Equal("approval-needed", (await ChangePinAsync(other)).Problem);

        // Once, also at the same moment. In a new minute, because each of these is a turn with a PIN.
        _clock.Advance(TimeSpan.FromMinutes(1));
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ChangePinAsync(_phone.Same())));
        Assert.Equal(1, answers.Count(answer => answer.Status == HttpStatusCode.NoContent));
        Assert.Equal(4, answers.Count(answer => answer.Problem == "approval-needed"));

        // For five minutes.
        _clock.Advance(TimeSpan.FromMinutes(1));
        foreach (var (late, status) in ((TimeSpan, HttpStatusCode)[])[(FiveMinutes - TimeSpan.FromSeconds(1), HttpStatusCode.NoContent), (FiveMinutes, HttpStatusCode.Forbidden)])
        {
            await _phone.ApproveAsync("changePin", _faceId);
            _clock.Advance(late / 2);
            await _phone.TouchAsync();
            _clock.Advance(late - (late / 2));
            Assert.Equal(status, (await ChangePinAsync(_phone, "864209")).Status);
        }
    }

    /// <summary>
    /// A thief with a copy of the cookie is on the same session, and waits for the owner to approve something. Then they
    /// send their own PIN, or their own face.
    /// </summary>
    [Fact]
    public async Task Whoever_copied_the_cookie_cannot_use_an_approval_that_the_owner_gives()
    {
        // Right after signing up, too, when the owner can turn Face ID on without another approval.
        var thief = _phone.Copy();
        Assert.True(await thief.SeesPersonAsync());
        Assert.Equal("approval-needed", (await thief.PostAsync("/me/passkey/options")).Problem);
        await _phone.TurnOnFaceIdAsync(_faceId);

        await _phone.ApproveAsync("changePin");
        foreach (var guess in (string?[])[null, "approved", new('A', 43), $"{_phone.Approval}A", _phone.Approval?.ToUpperInvariant()])
        {
            thief.Approval = guess;
            Assert.Equal("approval-needed", (await ChangePinAsync(thief, "864209")).Problem);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status); // and the thief hasn't used it up
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(NewPin)).Status);
    }

    /// <summary>
    /// Somebody who knew the old PIN has approved things on another phone. The owner notices, and changes their PIN.
    /// </summary>
    [Fact]
    public async Task What_was_approved_with_the_old_PIN_is_worth_nothing_after_the_PIN_was_changed()
    {
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        await other.SignInAsync();
        var (changing, adding, making) = (other.Same(), other.Same(), other.Same());
        await changing.ApproveAsync("changePin");
        await adding.ApproveAsync("addPasskey");
        await making.ApproveAsync("addPasskey");
        using var theirFace = new PasskeyMaker();
        var made = theirFace.Make(await making.AskAsync("/me/passkey/options", property: "new"));

        await _phone.ApproveAsync("changePin");
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status);

        Assert.Equal("approval-needed", (await ChangePinAsync(changing, "864209")).Problem);
        Assert.Equal("approval-needed", (await adding.PostAsync("/me/passkey/options")).Problem);
        Assert.Equal("challenge-over", (await making.PostAsync("/me/passkey", new { passkey = made })).Problem);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(NewPin)).Status);
    }

    /// <summary>
    /// "This PIN is too easy" also means "it is a part of your number", which an open phone shows only in part. And each
    /// try is a turn with the PIN, which the owner then doesn't have.
    /// </summary>
    [Fact]
    public async Task Without_an_approval_nobody_hears_anything_about_a_PIN_or_uses_up_its_turns()
    {
        _clock.Advance(TimeSpan.FromMinutes(1));
        for (var i = 0; i < 12; i++)
        {
            foreach (var pin in (string[])["123456", _number[^6..], NewPin])
            {
                Assert.Equal("approval-needed", (await ChangePinAsync(_phone, pin)).Problem);
            }
        }

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync()).Status);
    }

    [Fact]
    public async Task Signing_out_takes_an_approval_along()
    {
        await _phone.ApproveAsync("changePin");
        var again = new Browser(_copy.Http);
        await again.ProveAsync(_number);
        await _phone.SignOutAsync();
        await again.SignInAsync();

        again.Approval = _phone.Approval;
        Assert.Equal("approval-needed", (await ChangePinAsync(again)).Problem);
    }

    [Fact]
    public async Task Whoever_chose_their_PIN_a_moment_ago_needs_no_approval_for_turning_Face_ID_on()
    {
        await _phone.TurnOnFaceIdAsync(_faceId);
        Assert.Equal("approval-needed", (await _phone.PostAsync("/me/passkey/options")).Problem); // only once
        Assert.Equal("approval-needed", (await ChangePinAsync(_phone)).Problem); // and only for this

        var slow = new Browser(_copy.Http);
        await slow.SignUpWithNewNumberAsync();
        _clock.Advance(FiveMinutes);
        await slow.UnlockAsync();
        Assert.Equal("approval-needed", (await slow.PostAsync("/me/passkey/options")).Problem);
    }

    [Fact]
    public async Task A_wrong_PIN_or_a_locked_app_approves_nothing()
    {
        Assert.Equal("wrong-pin", (await _phone.ApproveAsync("changePin", "999111")).Problem);
        Assert.Equal("approval-needed", (await ChangePinAsync(_phone)).Problem);

        _clock.Advance(FiveMinutes);
        Assert.Equal("locked", (await _phone.ApproveAsync("changePin")).Problem);
        await _phone.UnlockAsync();
        Assert.Equal("approval-needed", (await ChangePinAsync(_phone)).Problem);
    }

    [Theory]
    [InlineData("""{ "for": "changePin" }""")]
    [InlineData("""{ "for": "changePin", "pin": "481516", "passkey": {} }""")]
    [InlineData("""{ "for": "everything", "pin": "481516" }""")]
    [InlineData("""{ "pin": "481516" }""")]
    public async Task An_approval_says_what_it_is_for_and_has_exactly_one_proof(string body)
    {
        using var content = new StringContent(body, new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, (await _phone.PostAsync("/approvals", content)).Status);
    }

    [Fact]
    public async Task After_changing_the_PIN_only_the_new_one_works()
    {
        await _phone.ApproveAsync("changePin");
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status);

        _clock.Advance(FiveMinutes);
        Assert.Equal("wrong-pin", (await _phone.UnlockAsync()).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(NewPin)).Status);
        var other = new Browser(_copy.Http);
        await other.ProveAsync(_number);
        Assert.Equal("wrong-pin", (await other.SignInAsync()).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await other.SignInAsync(NewPin)).Status);
    }

    [Fact]
    public async Task A_new_PIN_follows_the_same_rules_and_a_bad_choice_costs_no_approval()
    {
        await _phone.ApproveAsync("changePin");

        Assert.Equal("obvious-pin", (await ChangePinAsync(_phone, "123456")).Problem);
        Assert.Equal("obvious-pin", (await ChangePinAsync(_phone, _number[^6..])).Problem);
        Assert.Equal(HttpStatusCode.BadRequest, (await ChangePinAsync(_phone, "12345")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status);
    }

    /// <summary>What somebody can do who typed the PIN wrong too often, and has Face ID.</summary>
    [Fact]
    public async Task With_Face_ID_a_locked_PIN_can_be_replaced_at_once()
    {
        await _phone.TurnOnFaceIdAsync(_faceId);
        for (var i = 0; i < 5; i++)
        {
            await _phone.ApproveAsync("changePin", "999111");
        }

        Assert.Equal("too-many-pins", (await _phone.ApproveAsync("changePin")).Problem);
        Assert.Equal(HttpStatusCode.NoContent, (await _phone.ApproveAsync("changePin", _faceId)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await _phone.UnlockAsync(NewPin)).Status);
        Assert.Equal("wrong-pin", (await _phone.UnlockAsync()).Problem); // and there are five new tries
    }

    /// <summary>Whether a PIN is easy depends on the person's number too, so this must not become a way to ask about it.</summary>
    [Fact]
    public async Task New_PINs_can_be_tried_only_ten_times_a_minute()
    {
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _phone.ApproveAsync("changePin");
        for (var i = 0; i < 9; i++)
        {
            Assert.Equal("obvious-pin", (await ChangePinAsync(_phone, "123456")).Problem);
        }

        Assert.Equal("too-many-pins", (await ChangePinAsync(_phone)).Problem);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.NoContent, (await ChangePinAsync(_phone)).Status);
    }

    private static Task<Answer> ChangePinAsync(Browser phone, string pin = NewPin) => phone.SendAsync(HttpMethod.Put, "/me/pin", new { pin });

    private static (HttpStatusCode Status, string? Problem) Refusal(Answer answer) => (answer.Status, answer.Problem);
}
