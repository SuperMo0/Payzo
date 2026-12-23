using System.Data.Common;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Payzo.Server.Modules.Payments;

namespace Payzo.Server.Tests.Payments;

/// <summary>
/// What an alarm can see (#56). The names and the words are fixed, so whoever changes one has to change the alarm too.
/// </summary>
public sealed class PaymentLogTests(PayzoServer server)
{
    [Fact]
    public async Task A_payment_that_stays_without_an_answer_is_counted_and_written_into_the_log()
    {
        await using var stage = Stage.Build(server);
        using var measured = new Measured(stage.Services);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var payment = await payer.PayAsync(recipient, 50_000);
        (stage.Messenger.Orders, stage.Messenger.Questions) = (Messenger.Lost, Messenger.Lost);

        foreach (var minutes in (int[])[1, 13])
        {
            await stage.TurnAsync(payment, TimeSpan.FromMinutes(minutes));
        }

        Assert.DoesNotContain(measured.All, one => one.Name == "payzo.payments.reported");
        await stage.TurnAsync(payment, TimeSpan.FromMinutes(2));
        await stage.TurnAsync(payment, TimeSpan.FromMinutes(2));

        Assert.Equal(("payzo.payments.reported", 1, "bank=jasmine reason=NoAnswer"), Assert.Single(measured.All, one => one.Name == "payzo.payments.reported"));
        Assert.Single(stage.Log.All, line => line == $"Payment {payment} needs people to look at it: NoAnswer.");
        Assert.Equal(["bank=jasmine reason= state=sending", "bank=jasmine reason= state=checking"], measured.All.Where(one => one.Name == "payzo.payments.steps").Select(one => one.Tags));
        // Nothing about the person, the amount or which payment it is.
        Assert.All(measured.All, one => Assert.DoesNotContain($"{payment}"[..8], one.Tags, StringComparison.Ordinal));
    }

    /// <summary>
    /// Many refusals because of a limit can mean that somebody empties an account as fast as they can, or that a limit is too low. So
    /// they are counted, before the approval and at it, and nothing says who it was.
    /// </summary>
    [Fact]
    public async Task What_is_refused_because_of_a_limit_is_counted_by_limit()
    {
        await using var stage = Stage.Build(server);
        using var measured = new Measured(stage.Services);
        var (payer, recipient) = (await stage.NewPersonAsync(), await stage.NewPersonAsync());
        var (first, second) = (await payer.IntentAsync(recipient, 3_000_000), await payer.IntentAsync(recipient, 2_500_000));
        Assert.DoesNotContain(measured.All, one => one.Name == "payzo.payments.over_limit");

        Assert.Equal("over-limit", (await payer.PrepareAsync(recipient.Phone, 5_000_001)).Problem);
        Assert.Equal(System.Net.HttpStatusCode.Created, (await payer.ApproveAsync(first)).Status);
        Assert.Equal("over-limit", (await payer.ApproveAsync(second)).Problem);

        Assert.Equal(
            [("payzo.payments.over_limit", 1, "at=intent limit=day"), ("payzo.payments.over_limit", 1, "at=payment limit=day")],
            measured.All.Where(one => one.Name == "payzo.payments.over_limit"));
    }

    /// <summary>
    /// A log line can be missed. So two numbers stay up as long as the payment has no ending: how many there are, and how old the
    /// oldest one is. They come from the database, so they are right after a restart too.
    /// </summary>
    [Fact]
    public async Task How_many_payments_have_no_ending_and_how_old_the_oldest_is_can_always_be_seen()
    {
        const string name = "payzo_measured";
        var database = await server.NewDatabaseAsync(name);
        Person payer;
        Guid payment;
        await using (var before = server.Start(settings: database))
        {
            (payer, var recipient) = (await server.NewPersonAsync(copy: before.Http), await server.NewPersonAsync(copy: before.Http));
            payment = await payer.PayAsync(recipient, 50_000);
            var done = await payer.PayAsync(recipient, 100);
            await server.AskAsync($"update payments.payments set state = 'checking', approved_at = approved_at - interval '2 hours', next_at = now() + interval '1 day' where id = '{payment}'", name);
            await server.AskAsync($"update payments.payments set state = 'completed' where id = '{done}'", name);
        }

        await using var copy = server.StartCarrying(database);
        using var measured = new Measured(copy.Services);
        Assert.NotNull(copy.Http);
        for (var i = 0; i < 200 && !measured.Look().Any(one => one.Name == "payzo.payments.unfinished"); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken); // it looks when it starts
        }

        var seen = measured.Look();
        Assert.Equal(("payzo.payments.unfinished", 1, "bank=jasmine state=checking"), Assert.Single(seen, one => one.Name == "payzo.payments.unfinished"));
        Assert.InRange(Assert.Single(seen, one => one.Name == "payzo.payments.oldest" && one.Tags == "bank=jasmine state=checking").Value, 7_190, 7_400);
    }

    /// <summary>The numbers are for an alarm. If they can't be counted, payments are sent all the same.</summary>
    [Fact]
    public async Task Payments_are_sent_also_when_nobody_can_count_them()
    {
        var database = await server.NewDatabaseAsync("payzo_uncounted");
        var broken = new CannotCount();
        await using var copy = server.StartCarrying(database, services: services => services.ConfigureDbContext<PaymentsDbContext>(options => options.AddInterceptors(broken)));
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));

        await payer.UntilAsync(await payer.PayAsync(recipient, 50_000), "completed");
        Assert.True(broken.HasBroken);
    }

    /// <summary>The same if counting only takes long. Nobody who has to send a payment waits for it.</summary>
    [Fact]
    public async Task Payments_are_sent_also_while_they_are_still_being_counted()
    {
        var database = await server.NewDatabaseAsync("payzo_slowly_counted");
        var slow = new NeverDoneCounting();
        await using var copy = server.StartCarrying(database, services: services => services.ConfigureDbContext<PaymentsDbContext>(options => options.AddInterceptors(slow)));
        var (payer, recipient) = (await server.NewPersonAsync(copy: copy.Http), await server.NewPersonAsync(copy: copy.Http));
        await slow.HasBegun.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        await payer.UntilAsync(await payer.PayAsync(recipient, 50_000), "completed");
    }

    private sealed class NeverDoneCounting : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _hasBegun = new();

        public Task HasBegun => _hasBegun.Task;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("GROUP BY", StringComparison.Ordinal))
            {
                _hasBegun.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken); // until the server stops
            }

            return result;
        }
    }

    private sealed class CannotCount : DbCommandInterceptor
    {
        public bool HasBroken { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("GROUP BY", StringComparison.Ordinal))
            {
                HasBroken = true;
                throw new TimeoutException("Counting takes too long.");
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>What one copy of the server measures.</summary>
    private sealed class Measured : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly List<(string Name, double Value, string Tags)> _all = [];

        public Measured(IServiceProvider services)
        {
            var factory = services.GetRequiredService<IMeterFactory>();
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "Payzo.Payments" && instrument.Meter.Scope == factory)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
            _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
            _listener.Start();
        }

        public IReadOnlyList<(string Name, double Value, string Tags)> All
        {
            get
            {
                lock (_all)
                {
                    return [.. _all];
                }
            }
        }

        /// <summary>What the numbers that stay up say now, as whoever collects them reads it.</summary>
        public IReadOnlyList<(string Name, double Value, string Tags)> Look()
        {
            lock (_all)
            {
                _all.Clear();
            }

            _listener.RecordObservableInstruments();
            return All;
        }

        public void Dispose() => _listener.Dispose();

        private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var text = string.Join(' ', tags.ToArray().OrderBy(tag => tag.Key, StringComparer.Ordinal).Select(tag => $"{tag.Key}={tag.Value}"));
            lock (_all)
            {
                _all.Add((instrument.Name, value, text));
            }
        }
    }
}
