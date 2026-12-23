using System.Security.Cryptography;
using BankMessages;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Modules.Banks.Connections.Gateway;

namespace Payzo.Server.Tests.Banks;

/// <summary>Which answers of a bank count. <see cref="SignedQuestionTests"/> has the questions, over the network.</summary>
public sealed class SignedMessageTests
{
    private const string Bank = "https://bank.example/";
    private const string Us = "payzo";
    private const string Kind = "camt.052.001.08";
    private const string Question = "the-question";

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly ECDsaSecurityKey _key = MessageKeys.Of(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    [Fact]
    public async Task The_answer_to_our_question_counts() => Assert.Equal("<xml/>", (await OpenAsync(Answer())).Text);

    [Theory]
    [InlineData("iss", "https://another-bank.example/")]
    [InlineData("aud", "another-app")]
    [InlineData("jti", "")]
    [InlineData("message", null)]
    public async Task Any_other_answer_does_not(string claim, string? value) =>
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Answer((claim, value))));

    /// <summary>
    /// The bank has signed it, and it is for us. So it is the bank's word, and whoever keeps messages as proof gets it, although it doesn't
    /// count. "The wrong time" is only said of an answer to our own question.
    /// </summary>
    [Theory]
    [InlineData("in_reply_to", "another-question", 0, WhyUncounted.AnotherQuestion)]
    [InlineData("in_reply_to", null, 0, WhyUncounted.AnotherQuestion)] // a question, sent back to us as if it were an answer
    [InlineData("in_reply_to", "another-question", 3_600, WhyUncounted.AnotherQuestion)]
    [InlineData("in_reply_to", Question, 3_600, WhyUncounted.WrongTime)]
    [InlineData("in_reply_to", Question, -3_600, WhyUncounted.WrongTime)]
    [InlineData("iat", null, 0, WhyUncounted.WrongTime)]
    [InlineData("exp", null, 0, WhyUncounted.WrongTime)]
    [InlineData("exp", long.MaxValue, 0, WhyUncounted.WrongTime)] // the end of the calendar
    [InlineData("exp", long.MinValue, 0, WhyUncounted.WrongTime)]
    public async Task A_signed_answer_that_does_not_count_is_handed_over_all_the_same(string claim, object? value, int secondsLater, WhyUncounted why)
    {
        var answer = Answer((claim, value));

        var error = await Assert.ThrowsAsync<UncountedMessageException>(() => OpenAsync(answer, new FakeTimeProvider(Now.AddSeconds(secondsLater))));

        Assert.Equal((why, "the-answer", "<xml/>", answer, _key.KeyId), (error.Why, error.Opened.Id, error.Opened.Text, error.Opened.Jwt, error.Opened.CheckedWith.KeyId));
        Assert.Equal(claim == "in_reply_to" ? value : Question, error.Opened.AnswerTo);
        Assert.DoesNotContain("xml", $"{error} {error.Opened}", StringComparison.Ordinal); // not even by accident in a log
    }

    /// <summary>What somebody else signed, or what is of another kind, isn't handed over, however wrong its time is.</summary>
    [Fact]
    public async Task What_is_not_the_word_of_the_bank_is_not_handed_over()
    {
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var late = new FakeTimeProvider(Now.AddHours(1));

        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.Sign(Header(), Payload(), stranger), late));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.Sign(Header(kind: "camt.054.001.08"), Payload(), _key.ECDsa), late));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Answer(("aud", "another-app")), late));
    }

    [Fact]
    public async Task An_answer_of_somebody_else_does_not_count_whatever_it_says_about_itself()
    {
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.Sign(Header(), Payload(), stranger)));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.Unsigned(Header("none"), Payload())));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.SignWithText(Header("HS256"), Payload(), _key.ECDsa.ExportSubjectPublicKeyInfo())));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Jws.Sign(Header(kind: "camt.054.001.08"), Payload(), _key.ECDsa)));
    }

    /// <summary>The name of the key is read before anything is checked, so whatever a bank sends has to be good enough for that.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("only.looks.right")]
    [InlineData("W10.e30.aaaa")] // a list in the place of the header
    public async Task What_is_no_message_names_no_key_and_does_not_count(string answer)
    {
        Assert.Null(SignedMessages.KeyIdOf(answer));
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(answer));
    }

    [Theory]
    [InlineData(-9, true)] // our clock is a little behind
    [InlineData(-11, false)]
    [InlineData(0, true)]
    [InlineData(309, true)]
    [InlineData(311, false)]
    public async Task An_answer_counts_for_five_minutes(int secondsLater, bool counts)
    {
        var answer = Answer();
        var clock = new FakeTimeProvider(Now.AddSeconds(secondsLater));

        Assert.Equal(counts, await Record.ExceptionAsync(() => OpenAsync(answer, clock)) is null);
    }

    /// <summary>Another library made these files (<c>make.py</c>), so this isn't only our own reading of the standards.</summary>
    [Fact]
    public async Task An_answer_that_another_program_signed_can_be_read()
    {
        var keys = JsonWebKeySet.Create(await ReadAsync("keys.json")).GetSigningKeys();
        var signed = await ReadAsync("answer.jwt");

        var opened = await new SignedMessages(_clock).OpenAnswerAsync(signed, "Q-1", Kind, sender: Bank, receiver: Us, keys);

        Assert.Equal(125_050, BalanceMessages.Read(opened.Text, "Q-1", "429511280739"));
        await Assert.ThrowsAsync<BadMessageException>(() => new SignedMessages(_clock).OpenAnswerAsync(signed, "Q-1", Kind, Bank, Us, [_key]));

        static Task<string> ReadAsync(string name) =>
            File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Banks", "made-with-pyjwt", name), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_key_is_named_the_same_as_by_another_program()
    {
        var published = Assert.Single(JsonWebKeySet.Create(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Banks", "made-with-pyjwt", "keys.json"))).Keys);
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new() { X = Base64UrlEncoder.DecodeBytes(published.X), Y = Base64UrlEncoder.DecodeBytes(published.Y) },
        });

        Assert.Equal(published.KeyId, MessageKeys.Of(key).KeyId);
    }

    [Fact]
    public async Task What_the_error_says_has_nothing_of_the_message_in_it()
    {
        var error = await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(Answer(("aud", "a-secret"))));

        Assert.DoesNotContain("a-secret", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_we_sign_can_be_checked_by_hand()
    {
        var signed = new SignedMessages(_clock).Sign(new("camt.060.001.05", "a-number", Us, Bank), "<xml/>", _key);

        var keys = System.Text.Json.JsonSerializer.SerializeToElement(MessageKeys.Publish([_key]));
        var (header, payload) = Jws.Open(signed, keys);
        Assert.Equal(("ES256", "camt.060.001.05+jwt"), (header.GetProperty("alg").GetString(), header.GetProperty("typ").GetString()));
        Assert.Equal(
            $$"""{"iss":"payzo","aud":"{{Bank}}","iat":{{Now.ToUnixTimeSeconds()}},"exp":{{Now.ToUnixTimeSeconds() + 300}},"jti":"a-number","message":"<xml/>"}""",
            $$"""{"iss":"{{payload.GetProperty("iss")}}","aud":"{{payload.GetProperty("aud")}}","iat":{{payload.GetProperty("iat")}},"exp":{{payload.GetProperty("exp")}},"jti":"{{payload.GetProperty("jti")}}","message":"{{payload.GetProperty("message")}}"}""");
        await Assert.ThrowsAsync<BadMessageException>(() => OpenAsync(signed));
        await Assert.ThrowsAsync<UncountedMessageException>(() => new SignedMessages(new FakeTimeProvider(Now.AddHours(1))).OpenAsync(signed, "camt.060.001.05", Us, Bank, [_key]));
    }

    private Task<OpenedMessage> OpenAsync(string jwt, TimeProvider? clock = null) =>
        new SignedMessages(clock ?? _clock).OpenAnswerAsync(jwt, Question, Kind, sender: Bank, receiver: Us, [_key]);

    private string Answer(params (string Claim, object? Value)[] changed) => Jws.Sign(Header(), Payload(changed), _key.ECDsa);

    private object Header(string algorithm = "ES256", string kind = Kind) => new { alg = algorithm, typ = $"{kind}+jwt", kid = _key.KeyId };

    private static Dictionary<string, object> Payload(params (string Claim, object? Value)[] changed)
    {
        var payload = new Dictionary<string, object?>
        {
            ["iss"] = Bank,
            ["aud"] = Us,
            ["iat"] = Now.ToUnixTimeSeconds(),
            ["exp"] = Now.ToUnixTimeSeconds() + 300,
            ["jti"] = "the-answer",
            ["in_reply_to"] = Question,
            ["message"] = "<xml/>",
        };
        foreach (var (claim, value) in changed)
        {
            payload[claim] = value;
        }

        return payload.Where(claim => claim.Value is not null).ToDictionary(claim => claim.Key, claim => claim.Value!);
    }
}
