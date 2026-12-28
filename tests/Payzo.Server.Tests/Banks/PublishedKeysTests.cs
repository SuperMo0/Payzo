using System.IO.Pipelines;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using BankMessages;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Payzo.Server.Tests.Banks;

/// <summary>How long the keys of the other side count, and how often we ask for them.</summary>
public sealed class PublishedKeysTests : IDisposable
{
    private static readonly Uri Address = new("https://bank.example/keys");

    private readonly FakeTimeProvider _clock = new(new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly OtherSide _bank = new();
    private readonly HttpClient _http;
    private readonly PublishedKeys _keys;

    public PublishedKeysTests() => (_http, _keys) = (new(_bank), new(_clock));

    public void Dispose() => _http.Dispose();

    [Fact]
    public async Task They_are_asked_for_every_fifteen_minutes()
    {
        var (first, second) = (_bank.Publish(), NewKey());

        Assert.Equal([first], await KnownAsync(first));
        _clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal([first], await KnownAsync(first));
        Assert.Equal(1, _bank.Asked);

        // A stolen key is taken out. A quarter of an hour later it counts nowhere.
        _bank.Publish(second);
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal([second.KeyId], await KnownAsync(first));
        Assert.Equal(2, _bank.Asked);
    }

    [Fact]
    public async Task A_new_key_is_asked_for_at_once_but_nobody_can_make_us_ask_all_the_time()
    {
        var (first, second) = (NewKey(), NewKey());
        _bank.Publish(first);
        await KnownAsync(first.KeyId);
        _bank.Publish(first, second);

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal([first.KeyId], await KnownAsync($"invented-{i}"));
        }

        Assert.Equal(1, _bank.Asked);
        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal([first.KeyId, second.KeyId], await KnownAsync(second.KeyId));
        Assert.Equal(2, _bank.Asked);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.OK, "nonsense")]
    public async Task While_the_other_side_is_down_its_keys_count_for_an_hour_and_no_longer(HttpStatusCode status, string says)
    {
        var key = _bank.Publish();
        await KnownAsync(key);
        (_bank.Status, _bank.Says) = (status, says);

        _clock.Advance(TimeSpan.FromMinutes(58));
        Assert.Equal([key], await KnownAsync(key));
        Assert.Equal([key], await KnownAsync(key));
        Assert.Equal(2, _bank.Asked); // and it isn't asked again each time

        _clock.Advance(TimeSpan.FromMinutes(3));
        await Assert.ThrowsAsync<UnreadableKeysException>(() => KnownAsync(key));
    }

    /// <summary>
    /// Anybody can bring a message that names an invented key. If that used up the only question in five minutes, the answer to our own question
    /// would be refused although its key is there, and a payment would wait.
    /// </summary>
    [Fact]
    public async Task What_anybody_brings_never_uses_up_the_question_for_our_own_answers()
    {
        var (first, second) = (NewKey(), NewKey());
        _bank.Publish(first);
        Assert.Equal([first.KeyId], await KnownAsync("invented", isFromAnybody: true));
        _bank.Publish(first, second);

        Assert.Equal([first.KeyId], await KnownAsync(second.KeyId, isFromAnybody: true));
        Assert.Equal(1, _bank.Asked);
        Assert.Equal([first.KeyId, second.KeyId], await KnownAsync(second.KeyId));
        Assert.Equal(2, _bank.Asked);

        // And whoever comes to the door has the new one now too.
        Assert.Equal([first.KeyId, second.KeyId], await KnownAsync(second.KeyId, isFromAnybody: true));
        Assert.Equal(2, _bank.Asked);
    }

    /// <summary>Somebody who hangs up each time would otherwise use up the question every five minutes, and nobody at the door would ever get an answer.</summary>
    [Fact]
    public async Task Whoever_hangs_up_does_not_stop_the_question()
    {
        var key = _bank.Publish();
        using var hangsUp = new CancellationTokenSource();
        _bank.WhenAsked = hangsUp.Cancel;

        await _keys.OfAsync(Address, "invented", _http, hangsUp.Token, isFromAnybody: true);

        Assert.Equal([key], await KnownAsync(key, isFromAnybody: true));
        Assert.Equal(1, _bank.Asked);
    }

    /// <summary>
    /// The connection to the bank dies in the middle of its answer, and nobody says so. Whoever waits behind that question would otherwise wait for good,
    /// also when the bank is long well again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_that_never_ends_holds_nobody_up_for_long(bool isFromAnybody)
    {
        var key = _bank.Publish();
        _bank.StopsInTheMiddle = true;
        var stuck = _keys.OfAsync(Address, key, _http, CancellationToken.None, isFromAnybody);

        _clock.Advance(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<UnreadableKeysException>(() => stuck.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        _bank.StopsInTheMiddle = false;
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal([key], await KnownAsync(key, isFromAnybody));
    }

    /// <summary>Nobody needs so many. Each could sign a message, and each of those that do goes into the audit log for good.</summary>
    [Fact]
    public async Task A_set_with_very_many_keys_does_not_count()
    {
        var key = _bank.Publish();
        await KnownAsync(key);
        _bank.Publish([.. Enumerable.Range(0, 20).Select(_ => NewKey())]);
        _clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(20, (await KnownAsync(key)).Count());

        _bank.Publish([.. Enumerable.Range(0, 21).Select(_ => NewKey())]);
        _clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(20, (await KnownAsync(key)).Count()); // those from before, as if the bank had said nothing
    }

    private static ECDsaSecurityKey NewKey() => MessageKeys.Of(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    private async Task<IEnumerable<string>> KnownAsync(string wanted, bool isFromAnybody = false) =>
        (await _keys.OfAsync(Address, wanted, _http, TestContext.Current.CancellationToken, isFromAnybody)).Select(key => key.KeyId);

    private sealed class OtherSide : HttpMessageHandler
    {
        public int Asked { get; private set; }

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string Says { get; set; } = "";

        public Action? WhenAsked { get; set; }

        public bool StopsInTheMiddle { get; set; }

        public string Publish()
        {
            var key = NewKey();
            Publish(key);
            return key.KeyId;
        }

        public void Publish(params ECDsaSecurityKey[] keys) => Says = JsonSerializer.Serialize(MessageKeys.Publish(keys));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(Address, request.RequestUri);
            Asked++;
            WhenAsked?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(Status) { Content = StopsInTheMiddle ? new StreamContent(new Pipe().Reader.AsStream()) : new StringContent(Says) });
        }
    }
}
