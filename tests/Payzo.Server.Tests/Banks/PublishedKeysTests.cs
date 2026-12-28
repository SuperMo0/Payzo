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
    private readonly PublishedKeys _keysForAnybody;

    public PublishedKeysTests() => (_http, _keys, _keysForAnybody) = (new(_bank), new(_clock), new(_clock, isForAnybody: true));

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
    /// Anybody can bring a message that names an invented key. That asks once in five minutes too. Until then nobody knows whether a key that we don't
    /// know is a new one, so nobody says that it is wrong. What we know already goes on counting.
    /// </summary>
    [Fact]
    public async Task At_the_door_a_key_that_may_be_new_is_not_called_wrong()
    {
        var (first, second) = (NewKey(), NewKey());
        _bank.Publish(first);
        Assert.Equal([first.KeyId], await KnownAsync("invented", isForAnybody: true)); // the bank has just said which it has
        _bank.Publish(first, second);

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([first.KeyId], await KnownAsync(first.KeyId, isForAnybody: true));
        Assert.Equal(TimeSpan.FromMinutes(4), (await Assert.ThrowsAsync<UnreadableKeysException>(() => KnownAsync(second.KeyId, isForAnybody: true))).AskAgainAfter);
        Assert.Equal(1, _bank.Asked);

        _clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal([first.KeyId, second.KeyId], await KnownAsync(second.KeyId, isForAnybody: true));
        Assert.Equal(2, _bank.Asked);
    }

    /// <summary>Somebody who hangs up each time would otherwise use up the question every five minutes, and nobody at the door would ever get an answer.</summary>
    [Fact]
    public async Task Whoever_hangs_up_does_not_stop_the_question()
    {
        var key = _bank.Publish();
        using var hangsUp = new CancellationTokenSource();
        _bank.WhenAsked = hangsUp.Cancel;

        await _keysForAnybody.OfAsync(Address, "invented", _http, hangsUp.Token);

        Assert.Equal([key], await KnownAsync(key, isForAnybody: true));
        Assert.Equal(1, _bank.Asked);
    }

    /// <summary>
    /// The connection to the bank dies in the middle of its answer, and nobody says so. Whoever waits behind that question would otherwise wait for good,
    /// also when the bank is long well again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_that_never_ends_holds_nobody_up_for_long(bool isForAnybody)
    {
        var key = _bank.Publish();
        _bank.StopsInTheMiddle = true;
        var stuck = (isForAnybody ? _keysForAnybody : _keys).OfAsync(Address, key, _http, CancellationToken.None);

        _clock.Advance(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<UnreadableKeysException>(() => stuck.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        _bank.StopsInTheMiddle = false;
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal([key], await KnownAsync(key, isForAnybody));
    }

    /// <summary>
    /// No key counts, and several answers of the bank come at the same moment. If each of them asked anew after the one before it, the last one would
    /// wait for all of these questions, and a payment would keep its place at the bank all that time.
    /// </summary>
    [Fact]
    public async Task Whoever_waits_behind_a_question_that_fails_does_not_ask_again()
    {
        _bank.StopsInTheMiddle = true;
        var waiting = Enumerable.Range(0, 3).Select(_ => _keys.OfAsync(Address, "a-key", _http, CancellationToken.None)).ToList();

        _clock.Advance(TimeSpan.FromSeconds(5));
        foreach (var one in waiting)
        {
            await Assert.ThrowsAsync<UnreadableKeysException>(() => one.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        }

        Assert.Equal(1, _bank.Asked);
        _bank.StopsInTheMiddle = false;
        var key = _bank.Publish();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([key], await KnownAsync(key)); // but the next answer asks at once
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

    private async Task<IEnumerable<string>> KnownAsync(string wanted, bool isForAnybody = false) =>
        (await (isForAnybody ? _keysForAnybody : _keys).OfAsync(Address, wanted, _http, TestContext.Current.CancellationToken)).Select(key => key.KeyId);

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
