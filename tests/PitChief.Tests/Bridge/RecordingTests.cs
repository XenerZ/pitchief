using System.Text;
using System.Text.Json;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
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
        public List<string> Order { get; } = [];

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
        {
            SimHub.Add((gameData, leaderboard));
            Order.Add("simhub:" + gameData);
        }

    }

    private static BridgeService NewBridge(IClock clock) =>
        new(new RaceStateBuilder(clock, new FuelStrategy()), clock);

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
        const string first = "{\"a\":\"zażółć\",\"n\":1}";
        const string second = "{\"a\":\"Box \\\"now\\\"\",\"n\":2}";

        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            Assert.True(rec.IsRecording);
            rec.OnSimHub(first, "[1]", clock.UtcNow);
            clock.Advance(TimeSpan.FromMilliseconds(250));
            rec.OnSimHub(second, null, clock.UtcNow);
            await rec.StopAsync();
            Assert.False(rec.IsRecording);
        }

        var sink = new CollectingInput();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.Equal(2, count);
        Assert.Equal(["simhub:" + first, "simhub:" + second], sink.Order);
        Assert.Equal((first, "[1]"), sink.SimHub[0]);
        Assert.Null(sink.SimHub[1].Field);
    }

    [Fact]
    public async Task Crewchief_events_of_older_recordings_are_skipped()
    {
        var path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var file = File.Create(path))
        await using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Compress))
        await using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
        {
            foreach (var ev in new[]
            {
                new RecordedEvent(0, RecordedEvent.SharedMemoryKind, null, "null"),
                new RecordedEvent(10, RecordedEvent.SimHubKind, null, "{}"),
                new RecordedEvent(20, RecordedEvent.MqttKind, "crewchief/telemetry", "{}"),
                new RecordedEvent(30, RecordedEvent.SharedMemoryKind, null, "{\"TickCount\":5}"),
            })
                await writer.WriteLineAsync(JsonSerializer.Serialize(ev));
        }

        var sink = new CollectingInput();
        var replayer = new SessionReplayer();
        var count = await replayer.ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.Equal(1, count);
        Assert.Equal(["simhub:{}"], sink.Order);
        Assert.Equal(3, replayer.SkippedLegacy);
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

        foreach (var (game, field) in RealResponses())
        {
            live.OnSimHub(game, field, clock.UtcNow);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        live.ProcessPending();
        await rec.StopAsync();

        // Replay into a fresh bridge on an identically positioned clock.
        var replayClock = new FakeClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMilliseconds(300));
        var replayed = NewBridge(replayClock);
        var count = await new SessionReplayer(replayClock).ReplayAsync(path, replayed, 0, CancellationToken.None);
        replayed.ProcessPending();

        Assert.Equal(3, count);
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
    public async Task Replay_with_speed_zero_does_not_wait()
    {
        var clock = new FakeClock();
        var path = NewPath();
        await using (var rec = new SessionRecorder(clock))
        {
            await rec.StartAsync(path);
            rec.OnSimHub("{}", null, clock.UtcNow);
            clock.Advance(TimeSpan.FromMinutes(10));
            rec.OnSimHub("{}", null, clock.UtcNow);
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
            rec.OnSimHub("{}", null, clock.UtcNow);
            clock.Advance(TimeSpan.FromMinutes(10));
            rec.OnSimHub("{}", null, clock.UtcNow);
            await rec.StopAsync();
        }

        var sink = new CollectingInput();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new SessionReplayer().ReplayAsync(path, sink, 1, cts.Token));
        // The first update went through; the wait for the second one was cancelled.
        Assert.Single(sink.SimHub);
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
        rec.OnSimHub("{}", null, clock.UtcNow);
        await rec.StopAsync();
        Assert.False(rec.IsRecording);
    }

    [Fact]
    public async Task Failure_while_flushing_on_stop_sets_fault_and_stop_does_not_throw()
    {
        var clock = new FakeClock();
        await using var rec = new SessionRecorder(clock, _ => new FailingStream(okBytes: 0));
        await rec.StartAsync(NewPath());
        rec.OnSimHub("{}", null, clock.UtcNow);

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
        rec.OnSimHub("{}", null, clock.UtcNow);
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
