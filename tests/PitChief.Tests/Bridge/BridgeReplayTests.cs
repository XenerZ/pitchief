using System.Text;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

/// <summary>Replay mode (R26): replays are isolated from live input and start from a clean state.</summary>
public sealed class BridgeReplayTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly RadioLog _radio = new();
    private readonly BridgeService _service;

    public BridgeReplayTests()
    {
        Directory.CreateDirectory(_folder);
        _service = new BridgeService(
            new NullSharedMemory(), new RaceStateBuilder(_clock, new FuelStrategy()), _radio, _clock);
    }

    public void Dispose()
    {
        _service.DisposeAsync().AsTask().GetAwaiter().GetResult();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private sealed class NullSharedMemory : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    private static SharedPhrase Phrase(int second, string text)
        => new(0, T0.AddSeconds(second), "Spotter", text, PhraseVoice.Spotter);

    private static CrewChiefSharedSnapshot Snapshot(long ticks, params SharedPhrase[] phrases) => new(2, 40, ticks, 0, phrases, false);

    private string Telemetry() => SimHubJson.Game(3);

    private IReadOnlyList<string> RadioTexts() => _radio.Entries.Select(e => e.Text).ToArray();

    private static async Task<int> CountEvents(string path)
    {
        var sink = new CountingInput();
        await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);
        return sink.Count;
    }

    [Fact]
    public async Task Replay_after_recording_in_the_same_run_shows_the_recorded_phrases()
    {
        var path = Path.Combine(_folder, "live.pcrec");
        var recorder = new SessionRecorder(_clock);
        await recorder.StartAsync(path);
        _service.Recorder = recorder;

        _service.OnSharedMemory(Snapshot(1, Phrase(0, "Car left")));
        _service.OnSharedMemory(Snapshot(2, Phrase(0, "Car left"), Phrase(5, "Clear left")));
        _service.OnSharedMemory(Snapshot(3, Phrase(0, "Car left"), Phrase(5, "Clear left"), Phrase(9, "Three wide")));
        _service.ProcessPending();
        _service.Recorder = null;
        await recorder.StopAsync();

        // Said live after the recording stopped: not part of the replay.
        _service.OnSharedMemory(Snapshot(4, Phrase(20, "Box this lap")));
        _service.ProcessPending();
        Assert.Equal(["Car left", "Clear left", "Three wide", "Box this lap"], RadioTexts());

        var input = _service.BeginReplay();
        try
        {
            Assert.Equal(3, await new SessionReplayer().ReplayAsync(path, input, 0, CancellationToken.None));
            _service.ProcessPending();
        }
        finally
        {
            _service.EndReplay();
        }

        // The log was cleared, so the same phrases are not deduplicated away; the live-only one is gone.
        Assert.Equal(["Car left", "Clear left", "Three wide"], RadioTexts());
    }

    [Fact]
    public async Task Live_input_is_ignored_and_not_recorded_during_a_replay()
    {
        var path = Path.Combine(_folder, "during.pcrec");
        var recorder = new SessionRecorder(_clock);
        await recorder.StartAsync(path);
        _service.Recorder = recorder;

        var input = _service.BeginReplay();
        _service.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.OnSharedMemory(Snapshot(500, Phrase(0, "live phrase")));
        _service.ProcessPending();

        Assert.Equal(0, _service.Stats.SnapshotsTotal);
        Assert.Empty(_radio.Entries);
        Assert.Null(_service.TickCount);
        Assert.False(_service.TickExpected);
        Assert.Null(_service.Current.Session);

        // Replayed input is processed, but never feeds the heartbeat nor the recorder.
        var replayed = Snapshot(99, Phrase(1, "replayed phrase"));
        input.OnSharedMemory(replayed);
        input.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.ProcessPending();

        Assert.Equal(["replayed phrase"], RadioTexts());
        Assert.Same(replayed, _service.Current.CrewChief);
        Assert.NotNull(_service.Current.Session);
        Assert.Equal(1, _service.Stats.SnapshotsTotal);
        Assert.Null(_service.TickCount);
        Assert.False(_service.TickExpected);
        Assert.Null(_service.SharedMemory);

        _service.EndReplay();
        _service.Recorder = null;
        await recorder.StopAsync();
        Assert.Equal(0, await CountEvents(path));

        // Live input resumes; the replay input no longer gets through.
        input.OnSharedMemory(Snapshot(7, Phrase(2, "late replayed")));
        _service.OnSharedMemory(Snapshot(600));
        _service.ProcessPending();
        Assert.Equal(600, _service.TickCount);
        Assert.True(_service.TickExpected);
        Assert.DoesNotContain("late replayed", RadioTexts());
    }

    [Fact]
    public void Begin_replay_resets_the_race_state()
    {
        _service.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.OnSharedMemory(Snapshot(10));
        _service.ProcessPending();
        Assert.NotNull(_service.Current.Session);

        _service.BeginReplay();
        _service.ProcessPending();
        _service.EndReplay();

        Assert.Null(_service.Current.Session);
        Assert.Null(_service.Current.Player);
        Assert.Null(_service.Current.CrewChief);
    }

    [Fact]
    public void Only_one_replay_at_a_time()
    {
        _service.BeginReplay();
        Assert.Throws<InvalidOperationException>(() => _service.BeginReplay());
        _service.EndReplay();
        _service.BeginReplay();
        _service.EndReplay();
        Assert.False(_service.IsReplaying);
    }

    [Fact]
    public void Replayed_input_still_queued_after_the_replay_ended_is_delivered_as_replayed()
    {
        // The replayer finishes feeding long before a busy consumer catches up: its tail must not pass for live data
        // (the telemetry service would reset the lap in progress, or save replayed laps).
        var seen = new List<bool>();
        using var subscription = _service.Subscribe(s => { if (s.Session is not null) seen.Add(_service.DeliveringReplay); }, 0);
        var input = _service.BeginReplay();
        input.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.EndReplay();
        _service.OnSimHub(SimHubJson.Game(4), null, _clock.UtcNow);
        _service.ProcessPending();

        Assert.Equal([true, false], seen);
        Assert.False(_service.DeliveringReplay);
    }

    private sealed class CountingInput : IBridgeInput
    {
        public int Count { get; private set; }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt) => Count++;

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot) => Count++;
    }
}
