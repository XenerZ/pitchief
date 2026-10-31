using System.Net;
using System.Net.Sockets;
using System.Text;
using MQTTnet;
using MQTTnet.Formatter;
using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class BridgeServiceTests
{
    private const string Topic = "crewchief/pitchief/1000/Le Mans Ultimate/Le Mans/Porsche 963/Race";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private sealed class FakeSharedMemory : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? Snapshot { get; set; }
        public CrewChiefSharedSnapshot? TryRead() => Snapshot;
    }

    private sealed class Rig
    {
        public Rig(IClock? clock = null)
        {
            Clock = clock ?? new FakeClock();
            Broker = new MqttBrokerHost(Clock);
            Radio = new RadioLog();
            Service = new BridgeService(Broker, Shm, new RaceStateBuilder(Clock, new FuelStrategy()), Radio, Clock);
        }

        public IClock Clock { get; }
        public FakeClock Fake => (FakeClock)Clock;
        public MqttBrokerHost Broker { get; }
        public FakeSharedMemory Shm { get; } = new();
        public RadioLog Radio { get; }
        public BridgeService Service { get; }
    }

    private static byte[] Payload(int lap) =>
        Encoding.UTF8.GetBytes(
            "{\"time\":1761825600000,\"telemetry\":{\"CurrentLap\":" + lap + ",\"FuelLeft\":30.0}}");

    private static MqttInbound Message(int lap, DateTimeOffset at) => new(Topic, Payload(lap), at);

    private static CrewChiefSharedSnapshot Snapshot(int status = 2, long ticks = 10, params SharedPhrase[] phrases) =>
        new(status, 40, ticks, 0, phrases, false);

    [Fact]
    public void Subscriber_with_10Hz_gets_at_most_10_states_per_second()
    {
        var rig = new Rig();
        var deliveries = new List<(DateTimeOffset At, int? Lap)>();
        using var _ = rig.Service.Subscribe(s => deliveries.Add((rig.Clock.UtcNow, s.Frame?.CurrentLap)), 10);

        var step = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
        for (var lap = 1; lap <= 60; lap++)
        {
            rig.Service.OnMqtt(Message(lap, rig.Clock.UtcNow));
            rig.Service.ProcessPending();
            rig.Fake.Advance(step);
        }

        Assert.InRange(deliveries.Count, 1, 10);

        // The newest state is not lost: it arrives as soon as the rate limit allows.
        rig.Fake.Advance(TimeSpan.FromMilliseconds(100));
        rig.Service.ProcessPending();

        Assert.Equal(60, deliveries[^1].Lap);
        for (var i = 1; i < deliveries.Count; i++)
            Assert.True(deliveries[i].At - deliveries[i - 1].At >= TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public void Subscriber_with_zero_hz_gets_every_state()
    {
        var rig = new Rig();
        var laps = new List<int?>();
        using var _ = rig.Service.Subscribe(s => laps.Add(s.Frame?.CurrentLap), 0);

        for (var lap = 1; lap <= 60; lap++)
            rig.Service.OnMqtt(Message(lap, rig.Clock.UtcNow));
        rig.Service.ProcessPending();

        Assert.Equal(Enumerable.Range(1, 60).Select(i => (int?)i), laps);
    }

    [Fact]
    public void Negative_hz_gets_every_state()
    {
        var rig = new Rig();
        var count = 0;
        using var _ = rig.Service.Subscribe(_ => count++, -5);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.OnMqtt(Message(2, rig.Clock.UtcNow));
        rig.Service.ProcessPending();

        Assert.Equal(2, count);
    }

    [Fact]
    public void Throttled_subscriber_gets_latest_state_later_without_further_input()
    {
        var rig = new Rig();
        var laps = new List<int?>();
        using var _ = rig.Service.Subscribe(s => laps.Add(s.Frame?.CurrentLap), 10);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.OnMqtt(Message(2, rig.Clock.UtcNow));
        rig.Service.OnMqtt(Message(3, rig.Clock.UtcNow));
        rig.Service.ProcessPending();
        Assert.Equal([1], laps);

        rig.Fake.Advance(TimeSpan.FromMilliseconds(99));
        rig.Service.ProcessPending();
        Assert.Equal([1], laps);

        rig.Fake.Advance(TimeSpan.FromMilliseconds(1));
        rig.Service.ProcessPending();
        Assert.Equal([1, 3], laps);

        rig.Fake.Advance(TimeSpan.FromSeconds(5));
        rig.Service.ProcessPending();
        Assert.Equal([1, 3], laps);
    }

    [Fact]
    public void Unsubscribe_stops_delivery()
    {
        var rig = new Rig();
        var count = 0;
        var subscription = rig.Service.Subscribe(_ => count++, 0);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.ProcessPending();
        subscription.Dispose();
        subscription.Dispose();
        rig.Service.OnMqtt(Message(2, rig.Clock.UtcNow));
        rig.Service.ProcessPending();

        Assert.Equal(1, count);
    }

    [Fact]
    public void Unsubscribe_cancels_a_pending_throttled_delivery()
    {
        var rig = new Rig();
        var count = 0;
        var subscription = rig.Service.Subscribe(_ => count++, 10);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.OnMqtt(Message(2, rig.Clock.UtcNow));
        rig.Service.ProcessPending();
        subscription.Dispose();
        rig.Fake.Advance(TimeSpan.FromSeconds(1));
        rig.Service.ProcessPending();

        Assert.Equal(1, count);
    }

    [Fact]
    public void Faulty_subscriber_does_not_affect_others_or_the_service()
    {
        var rig = new Rig();
        var good = 0;
        using var bad = rig.Service.Subscribe(_ => throw new InvalidOperationException("boom"), 0);
        using var ok = rig.Service.Subscribe(_ => good++, 0);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.OnMqtt(Message(2, rig.Clock.UtcNow));
        rig.Service.ProcessPending();

        Assert.Equal(2, good);
    }

    [Fact]
    public void Invalid_mqtt_messages_increment_parse_errors_without_throwing()
    {
        var rig = new Rig();
        var delivered = 0;
        using var _ = rig.Service.Subscribe(_ => delivered++, 0);
        var now = rig.Clock.UtcNow;

        rig.Service.OnMqtt(new MqttInbound("not/a/crewchief/topic", Encoding.UTF8.GetBytes("{}"), now));
        rig.Service.OnMqtt(new MqttInbound(Topic, Encoding.UTF8.GetBytes("{not json"), now));
        rig.Service.OnMqtt(new MqttInbound(Topic, Encoding.UTF8.GetBytes("{\"time\":1,\"telemetry\":5}"), now));
        rig.Service.ProcessPending();

        Assert.Equal(3, rig.Service.Stats.ParseErrors);
        Assert.Equal(3, rig.Service.Stats.MqttMessagesTotal);
        Assert.Equal(0, delivered);
        Assert.Same(RaceState.Empty, rig.Service.Current);

        rig.Service.OnMqtt(Message(1, now));
        rig.Service.ProcessPending();

        Assert.Equal(3, rig.Service.Stats.ParseErrors);
        Assert.Equal(4, rig.Service.Stats.MqttMessagesTotal);
        Assert.Equal(1, delivered);
    }

    [Fact]
    public void Shared_memory_snapshots_feed_radio_log_and_state()
    {
        var rig = new Rig();
        var states = new List<RaceState>();
        using var _ = rig.Service.Subscribe(states.Add, 0);
        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 10, 30, 12, 0, 5, TimeSpan.Zero), "Jim (default)",
            "box this lap", PhraseVoice.Chief);
        var snapshot = Snapshot(2, 77, phrase);

        rig.Service.OnSharedMemory(snapshot);
        Assert.Empty(rig.Radio.Entries);
        rig.Service.ProcessPending();

        Assert.Equal("box this lap", Assert.Single(rig.Radio.Entries).Text);
        Assert.Same(snapshot, rig.Service.Current.CrewChief);
        Assert.Same(snapshot, Assert.Single(states).CrewChief);
        Assert.Equal(77, rig.Service.Stats.LastTickCount);
    }

    [Fact]
    public void Mqtt_telemetry_updates_state_and_stats()
    {
        var rig = new Rig();
        var start = rig.Clock.UtcNow;

        rig.Service.OnMqtt(Message(4, start));
        rig.Service.ProcessPending();

        var state = rig.Service.Current;
        Assert.Equal(4, state.Frame!.CurrentLap);
        Assert.True(state.InSession);
        Assert.Equal(start, rig.Service.Stats.LastMqttAt);
        Assert.Equal(1, rig.Service.Stats.MqttMessagesTotal);

        rig.Fake.Advance(TimeSpan.FromSeconds(3));
        Assert.False(rig.Service.Current.InSession);
        Assert.Equal(4, rig.Service.Current.Frame!.CurrentLap);
    }

    [Fact]
    public void In_session_expiry_is_published_on_the_next_shared_memory_poll()
    {
        var rig = new Rig();
        var states = new List<RaceState>();
        using var _ = rig.Service.Subscribe(states.Add, 0);

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.ProcessPending();
        Assert.True(Assert.Single(states).InSession);

        rig.Service.OnSharedMemory(null);
        rig.Service.ProcessPending();
        Assert.Single(states);

        rig.Fake.Advance(TimeSpan.FromSeconds(3));
        rig.Service.OnSharedMemory(null);
        rig.Service.ProcessPending();

        Assert.Equal(2, states.Count);
        Assert.False(states[1].InSession);
    }

    [Fact]
    public void Mqtt_rate_is_measured_over_a_sliding_one_second_window()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Service.Stats.MqttMessagesPerSecond);

        for (var i = 0; i < 5; i++) rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Fake.Advance(TimeSpan.FromMilliseconds(500));
        for (var i = 0; i < 5; i++) rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        Assert.Equal(10, rig.Service.Stats.MqttMessagesPerSecond);

        rig.Fake.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Equal(5, rig.Service.Stats.MqttMessagesPerSecond);

        rig.Fake.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, rig.Service.Stats.MqttMessagesPerSecond);
        Assert.Equal(10, rig.Service.Stats.MqttMessagesTotal);
    }

    [Fact]
    public void Subscribe_rejects_null_callback()
    {
        var rig = new Rig();
        Assert.Throws<ArgumentNullException>(() => rig.Service.Subscribe(null!, 10));
    }

    [Fact]
    public async Task Dispose_is_idempotent_without_start_and_input_after_it_is_ignored()
    {
        var rig = new Rig();
        await rig.Service.DisposeAsync();
        await rig.Service.DisposeAsync();

        rig.Service.OnMqtt(Message(1, rig.Clock.UtcNow));
        rig.Service.OnSharedMemory(Snapshot());
        rig.Service.ProcessPending();

        Assert.Same(RaceState.Empty, rig.Service.Current);
    }

    [Fact]
    public async Task Start_receives_real_mqtt_through_the_broker_and_delivers_on_the_consumer_loop()
    {
        var rig = new Rig(new SystemClock());
        await using var service = rig.Service;
        var first = new TaskCompletionSource<RaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var last = new TaskCompletionSource<RaceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        // 5 Hz: lap 2 arrives inside the rate-limit window and must still be delivered by the trailing wake-up.
        using var _ = service.Subscribe(s =>
        {
            if (s.Frame?.CurrentLap == 1) first.TrySetResult(s);
            if (s.Frame?.CurrentLap == 2) last.TrySetResult(s);
        }, 5);

        await service.StartAsync(0, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(0, CancellationToken.None));

        var client = new MqttClientFactory().CreateMqttClient();
        try
        {
            using var cts = new CancellationTokenSource(Timeout);
            await client.ConnectAsync(new MqttClientOptionsBuilder()
                .WithTcpServer("127.0.0.1", rig.Broker.Port)
                .WithClientId("test-" + Guid.NewGuid().ToString("N"))
                .WithProtocolVersion(MqttProtocolVersion.V311)
                .Build(), cts.Token);
            foreach (var lap in new[] { 1, 2 })
                await client.PublishAsync(new MqttApplicationMessageBuilder()
                    .WithTopic(Topic)
                    .WithPayload(Payload(lap))
                    .Build(), cts.Token);

            Assert.Equal(1, (await first.Task.WaitAsync(Timeout)).Frame!.CurrentLap);
            Assert.Equal(2, (await last.Task.WaitAsync(Timeout)).Frame!.CurrentLap);
            Assert.Equal(2, service.Stats.MqttMessagesTotal);
            Assert.NotNull(service.Stats.LastMqttAt);
        }
        finally
        {
            client.Dispose();
        }
    }

    [Fact]
    public async Task Start_polls_shared_memory_into_heartbeat_and_radio_log()
    {
        var rig = new Rig(new SystemClock());
        await using var service = rig.Service;
        var phrase = new SharedPhrase(0, DateTimeOffset.UtcNow, "Jim (default)", "gap ahead", PhraseVoice.Chief);
        rig.Shm.Snapshot = Snapshot(2, 123, phrase);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = service.Subscribe(s => { if (s.CrewChief is not null) seen.TrySetResult(); }, 0);

        await service.StartAsync(0, CancellationToken.None);
        await seen.Task.WaitAsync(Timeout);

        Assert.Equal(123, service.TickCount);
        Assert.True(service.TickExpected);
        Assert.Equal("gap ahead", Assert.Single(rig.Radio.Entries).Text);
    }

    [Fact]
    public async Task Cancelled_start_does_nothing_and_can_be_retried()
    {
        var rig = new Rig();
        await using var service = rig.Service;

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.StartAsync(0, cancelled.Token));
        Assert.False(rig.Broker.IsRunning);

        await service.StartAsync(0, CancellationToken.None);
        Assert.True(rig.Broker.IsRunning);
    }

    [Fact]
    public async Task Failed_broker_start_is_rolled_back_so_start_can_be_attempted_again()
    {
        var rig = new Rig();
        await using var service = rig.Service;
        await rig.Broker.StartAsync(0, CancellationToken.None);

        // The broker refuses a second start; the service must not report "already started" afterwards.
        var first = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(0, CancellationToken.None));
        var second = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(0, CancellationToken.None));

        Assert.Contains("broker", first.Message);
        Assert.Contains("broker", second.Message);
    }
}
