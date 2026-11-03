using System.Text;
using System.Text.Json;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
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
        public List<(string Game, string? Field)> SimHub { get; } = [];
        public List<CrewChiefSharedSnapshot?> Shm { get; } = [];
        public List<string> Order { get; } = [];

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
        {
            SimHub.Add((gameData, leaderboard));
            Order.Add("simhub:" + gameData);
        }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
        {
            Shm.Add(snapshot);
            Order.Add("shm:" + (snapshot?.TickCount.ToString() ?? "null"));
        }
    }

    private static CrewChiefSharedSnapshot Snapshot(long ticks, params SharedPhrase[] phrases) =>
        new(2, 40, ticks, 0, phrases, true);

    private static BridgeService NewBridge(IClock clock) =>
        new(new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), new RadioLog(), clock);

    private sealed class NullShm : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    /// <summary>Step 0 responses: AC on track (game data + field), LMU in the pits, LMU on track.</summary>
    private static List<(string Game, string? Field)> RealResponses() =>
    [
        (Fixture("ac-track.gamedata.json"), Fixture("ac-track.leaderboard.json")),
        (Fixture("lmu-pits.gamedata.json"), Fixture("lmu-pits.leaderboard.json")),
        (Fixture("lmu-track.gamedata.json"), Fixture("lmu-track.leaderboard.json")),
    ];

    private static string Fixture(string name) => PitChief.Tests.SimHub.SimHubParserTests.Fixture(name);

    [Fact]
    public async Task Record_then_replay_delivers_same_events_in_order()
    {
        var clock = new FakeClock();
        var path = NewPath();
        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.FromHours(2)), "Chief", "Box \"now\" – zażółć", PhraseVoice.Spotter);
        const string payload = "{\"a\":\"zażółć\",\"n\":1}";

        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            Assert.True(rec.IsRecording);
            rec.OnSimHub(payload, "[1]", clock.UtcNow);
            clock.Advance(TimeSpan.FromMilliseconds(250));
            rec.OnSharedMemory(Snapshot(5, phrase));
            clock.Advance(TimeSpan.FromMilliseconds(250));
            rec.OnSharedMemory(null);
            rec.OnSimHub(payload, null, clock.UtcNow);
            await rec.StopAsync();
            Assert.False(rec.IsRecording);
        }

        var sink = new CollectingInput();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.Equal(4, count);
        Assert.Equal(["simhub:" + payload, "shm:5", "shm:null", "simhub:" + payload], sink.Order);
        Assert.Equal((payload, "[1]"), sink.SimHub[0]);
        Assert.Null(sink.SimHub[1].Field);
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
        rec.OnSimHub("{}", null, clock.UtcNow);
        await rec.StopAsync();

        using var gz = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
        var line = new StreamReader(gz).ReadLine()!;
        var ev = JsonSerializer.Deserialize<RecordedEvent>(line)!;
        Assert.Equal(new RecordedEvent(1500, "simhub", null, "{}"), ev);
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
        foreach (var (game, field) in RealResponses())
        {
            live.OnSimHub(game, field, clock.UtcNow);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        live.OnSharedMemory(Snapshot(2, phrase));
        live.OnSharedMemory(null);
        live.ProcessPending();
        await rec.StopAsync();

        // Replay into a fresh bridge on an identically positioned clock.
        var replayClock = new FakeClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(300));
        var replayed = NewBridge(replayClock);
        var count = await new SessionReplayer(replayClock).ReplayAsync(path, replayed, 0, CancellationToken.None);
        replayed.ProcessPending();

        Assert.Equal(6, count);
        Assert.NotNull(live.Current.Session);
        Assert.NotNull(live.Current.Player);
        Assert.Equal(live.Current.Session, replayed.Current.Session);
        Assert.Equal(live.Current.Fuel, replayed.Current.Fuel);
        Assert.Equal(JsonSerializer.Serialize(live.Current.Player), JsonSerializer.Serialize(replayed.Current.Player));   // tyre arrays compare by reference
        Assert.Equal(live.Current.Drivers.Select(d => d.Key), replayed.Current.Drivers.Select(d => d.Key));
        Assert.Equal(live.Stats.SnapshotsTotal, replayed.Stats.SnapshotsTotal);
        Assert.Equal(live.Stats.ParseFailures, replayed.Stats.ParseFailures);
    }

    [Fact]
    public async Task Replay_into_bridge_yields_same_radio_log()
    {
        var path = NewPath();
        var clock = new FakeClock();
        var radioLive = new RadioLog();
        var live = new BridgeService(new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), radioLive, clock);
        await using var rec = new SessionRecorder(clock);
        live.Recorder = rec;
        await rec.StartAsync(path);
        var phrase = new SharedPhrase(0, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "Chief", "Box this lap", PhraseVoice.Chief);
        live.OnSharedMemory(Snapshot(1, phrase));
        live.ProcessPending();
        await rec.StopAsync();

        var radioReplay = new RadioLog();
        var replayed = new BridgeService(new NullShm(), new RaceStateBuilder(clock, new FuelStrategy()), radioReplay, clock);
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

    private sealed class FailingStream(long okBytes) : Stream
    {
        private long _written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() { if (_written >= okBytes) throw new IOException("disk full"); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_written + count > okBytes) throw new IOException("disk full");
            _written += count;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(1);
    }

    [Fact]
    public async Task Mid_stream_write_failure_stops_recording_sets_fault_and_stop_does_not_throw()
    {
        var clock = new FakeClock();
        await using var rec = new SessionRecorder(clock, _ => new FailingStream(okBytes: 0));
        await rec.StartAsync(NewPath());

        // Incompressible payloads so gzip hits the stream while we are still recording.
        var big = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(200_000));
        for (var i = 0; i < 20 && rec.IsRecording; i++)
        {
            rec.OnSimHub(big, null, clock.UtcNow);
            await Task.Delay(5);
        }

        await WaitUntilAsync(() => !rec.IsRecording);
        Assert.False(rec.IsRecording);
        Assert.IsType<IOException>(rec.Fault);

        // Further input is dropped, not queued.
        rec.OnSimHub(big, null, clock.UtcNow);
        rec.OnSharedMemory(null);
        await rec.StopAsync();
        Assert.False(rec.IsRecording);
    }

    [Fact]
    public async Task Failure_while_flushing_on_stop_sets_fault_and_stop_does_not_throw()
    {
        var clock = new FakeClock();
        await using var rec = new SessionRecorder(clock, _ => new FailingStream(okBytes: 0));
        await rec.StartAsync(NewPath());
        rec.OnSharedMemory(null);

        await rec.StopAsync(); // the failure only surfaces when gzip flushes on close

        Assert.False(rec.IsRecording);
        Assert.IsType<IOException>(rec.Fault);
    }

    [Fact]
    public async Task Start_after_fault_clears_fault_and_records_again()
    {
        var clock = new FakeClock();
        var fail = true;
        await using var rec = new SessionRecorder(clock, p => fail ? new FailingStream(0) : new FileStream(p, FileMode.Create));
        await rec.StartAsync(NewPath());
        await rec.StopAsync();
        Assert.NotNull(rec.Fault);

        fail = false;
        var path = NewPath();
        await rec.StartAsync(path);
        Assert.Null(rec.Fault);
        rec.OnSharedMemory(null);
        await rec.StopAsync();

        Assert.Null(rec.Fault);
        var sink = new CollectingInput();
        Assert.Equal(1, await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None));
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
                rec.OnSimHub("{\"i\":" + i + ",\"pad\":\"" + Guid.NewGuid() + "\"}", null, clock.UtcNow);
                clock.Advance(TimeSpan.FromMilliseconds(10));
            }

            await rec.StopAsync();
        }

        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..(bytes.Length * 2 / 3)]);

        var sink = new CollectingInput();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.InRange(count, 1, 199);
        Assert.Equal(count, sink.SimHub.Count);
        for (var i = 0; i < count; i++)
            Assert.StartsWith("{\"i\":" + i + ",", sink.SimHub[i].Game);
    }
}
