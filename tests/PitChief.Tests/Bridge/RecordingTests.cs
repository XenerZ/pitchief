using System.Text;
using System.Text.Json;
using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class RecordingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-rec-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private string NewPath() => Path.Combine(_dir, "sub", "test.pcrec");

    private sealed class CollectingInput : IBridgeInput
    {
        public List<MqttInbound> Mqtt { get; } = [];
        public List<CrewChiefSharedSnapshot?> Shm { get; } = [];
        public List<string> Order { get; } = [];

        public void OnMqtt(MqttInbound inbound) { Mqtt.Add(inbound); Order.Add("mqtt:" + inbound.Topic); }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
        {
            Shm.Add(snapshot);
            Order.Add("shm:" + (snapshot?.TickCount.ToString() ?? "null"));
        }
    }

    private static CrewChiefSharedSnapshot Snapshot(long ticks, params SharedPhrase[] phrases) =>
        new(2, 40, ticks, 0, phrases, true);

    private static BridgeService NewBridge(IClock clock) =>
        new(new MqttBrokerHost(clock), new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), new RadioLog(), clock);

    private sealed class NullShm : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Mqtt");

    private static List<(string Topic, byte[] Payload)> M0Messages()
    {
        using var map = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, "fixtures.json")));
        var list = new List<(string, byte[])>();
        foreach (var name in new[] { "ac-monza-newsession-1.json", "ac-monza-race-1.json", "ac-monza-race-1.json", "lmu-full.json" })
            list.Add((map.RootElement.GetProperty(name).GetString()!, File.ReadAllBytes(Path.Combine(FixtureDir, name))));
        return list;
    }

    [Fact]
    public async Task Record_then_replay_delivers_same_events_in_order()
    {
        var clock = new FakeClock();
        var path = NewPath();
        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.FromHours(2)), "Chief", "Box \"now\" – zażółć", PhraseVoice.Spotter);
        var payload = Encoding.UTF8.GetBytes("{\"a\":\"zażółć\",\"n\":1}");

        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            Assert.True(rec.IsRecording);
            rec.OnMqtt(new MqttInbound("t/one", payload, clock.UtcNow));
            clock.Advance(TimeSpan.FromMilliseconds(250));
            rec.OnSharedMemory(Snapshot(5, phrase));
            clock.Advance(TimeSpan.FromMilliseconds(250));
            rec.OnSharedMemory(null);
            rec.OnMqtt(new MqttInbound("t/two", payload, clock.UtcNow));
            await rec.StopAsync();
            Assert.False(rec.IsRecording);
        }

        var sink = new CollectingInput();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.Equal(4, count);
        Assert.Equal(["mqtt:t/one", "shm:5", "shm:null", "mqtt:t/two"], sink.Order);
        Assert.Equal(payload, sink.Mqtt[0].Payload.ToArray());
        var back = sink.Shm[0]!;
        Assert.Equal((2, 40, 5L, 0, true), (back.UpdateStatus, back.TickRate, back.TickCount, back.LastPhraseIndex, back.IsPlaying));
        Assert.Equal([phrase], back.Phrases);
        Assert.Null(sink.Shm[1]);
    }

    [Fact]
    public async Task Recorder_stores_time_since_start_and_rejects_second_start()
    {
        var clock = new FakeClock();
        var path = NewPath();
        await using var rec = new SessionRecorder(clock);
        await rec.StartAsync(path);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rec.StartAsync(path));

        clock.Advance(TimeSpan.FromMilliseconds(1500));
        rec.OnMqtt(new MqttInbound("t", "{}"u8.ToArray(), clock.UtcNow));
        await rec.StopAsync();

        using var gz = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
        var line = new StreamReader(gz).ReadLine()!;
        var ev = JsonSerializer.Deserialize<RecordedEvent>(line)!;
        Assert.Equal(new RecordedEvent(1500, "mqtt", "t", "{}"), ev);
    }

    [Fact]
    public async Task Replay_into_bridge_produces_same_final_state_as_live()
    {
        var path = NewPath();
        var clock = new FakeClock();

        // Live: events go through the bridge, which forwards them to the recorder.
        var live = NewBridge(clock);
        await using var rec = new SessionRecorder(clock);
        live.Recorder = rec;
        await rec.StartAsync(path);

        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "Chief", "Fuel is fine", PhraseVoice.Chief);
        live.OnSharedMemory(Snapshot(1));
        foreach (var (topic, payload) in M0Messages())
        {
            live.OnMqtt(new MqttInbound(topic, payload, clock.UtcNow));
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        live.OnSharedMemory(Snapshot(2, phrase));
        live.OnSharedMemory(null);
        live.ProcessPending();
        await rec.StopAsync();

        // Replay into a fresh bridge on an identically positioned clock.
        var replayClock = new FakeClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(400));
        var replayed = NewBridge(replayClock);
        var count = await new SessionReplayer(replayClock).ReplayAsync(path, replayed, 0, CancellationToken.None);
        replayed.ProcessPending();

        Assert.Equal(7, count);
        Assert.NotNull(live.Current.Session);
        Assert.NotNull(live.Current.Frame);
        Assert.Equal(live.Current.Session, replayed.Current.Session);
        Assert.Equal(live.Current.Fuel, replayed.Current.Fuel);
        Assert.Equal(live.Current.Frame, replayed.Current.Frame);
        Assert.Equal(live.Stats.MqttMessagesTotal, replayed.Stats.MqttMessagesTotal);
        Assert.Equal(live.Stats.ParseErrors, replayed.Stats.ParseErrors);
    }

    [Fact]
    public async Task Replay_into_bridge_yields_same_radio_log()
    {
        var path = NewPath();
        var clock = new FakeClock();
        var radioLive = new RadioLog();
        var live = new BridgeService(new MqttBrokerHost(clock), new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), radioLive, clock);
        await using var rec = new SessionRecorder(clock);
        live.Recorder = rec;
        await rec.StartAsync(path);
        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "Chief", "Box this lap", PhraseVoice.Chief);
        live.OnSharedMemory(Snapshot(1, phrase));
        live.ProcessPending();
        await rec.StopAsync();

        var radioReplay = new RadioLog();
        var replayed = new BridgeService(new MqttBrokerHost(clock), new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), radioReplay, clock);
        await new SessionReplayer(clock).ReplayAsync(path, replayed, 0, CancellationToken.None);
        replayed.ProcessPending();

        Assert.Single(radioLive.Entries);
        Assert.Equal(radioLive.Entries.Count, radioReplay.Entries.Count);
        Assert.Equal(radioLive.Entries[0], radioReplay.Entries[0]);
    }

    [Fact]
    public async Task Replay_with_speed_zero_does_not_wait()
    {
        var clock = new FakeClock();
        var path = NewPath();
        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            rec.OnSharedMemory(null);
            clock.Advance(TimeSpan.FromMinutes(10));
            rec.OnSharedMemory(null);
            await rec.StopAsync();
        }

        var sink = new CollectingInput();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);
        sw.Stop();

        Assert.Equal(2, count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Replay_with_positive_speed_waits_and_honours_cancellation()
    {
        var clock = new FakeClock();
        var path = NewPath();
        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            rec.OnSharedMemory(null);
            clock.Advance(TimeSpan.FromMinutes(10));
            rec.OnSharedMemory(null);
            await rec.StopAsync();
        }

        var sink = new CollectingInput();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new SessionReplayer().ReplayAsync(path, sink, 1, cts.Token));
        Assert.Single(sink.Shm);
    }

    [Fact]
    public async Task Truncated_file_replays_complete_lines_and_stops_cleanly()
    {
        var clock = new FakeClock();
        var path = NewPath();
        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            for (var i = 0; i < 200; i++)
            {
                rec.OnMqtt(new MqttInbound("t/" + i, Encoding.UTF8.GetBytes("{\"i\":" + i + ",\"pad\":\"" + Guid.NewGuid() + "\"}"), clock.UtcNow));
                clock.Advance(TimeSpan.FromMilliseconds(10));
            }

            await rec.StopAsync();
        }

        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..(bytes.Length * 2 / 3)]);

        var sink = new CollectingInput();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.InRange(count, 1, 199);
        Assert.Equal(count, sink.Mqtt.Count);
        for (var i = 0; i < count; i++)
            Assert.Equal("t/" + i, sink.Mqtt[i].Topic);
    }
}
