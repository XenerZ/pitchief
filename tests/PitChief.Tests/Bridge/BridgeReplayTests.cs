using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.State;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

/// <summary>Replay mode (R26): replays are isolated from live input and start from a clean state.</summary>
public sealed class BridgeReplayTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly BridgeService _service;

    public BridgeReplayTests()
    {
        Directory.CreateDirectory(_folder);
        _service = new BridgeService(new RaceStateBuilder(_clock, new FuelStrategy()), _clock);
    }

    public void Dispose()
    {
        _service.DisposeAsync().AsTask().GetAwaiter().GetResult();
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private string Telemetry() => SimHubJson.Game(3);

    private static async Task<int> CountEvents(string path)
    {
        var sink = new CountingInput();
        await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);
        return sink.Count;
    }

    [Fact]
    public async Task Replay_after_recording_in_the_same_run_ends_where_the_recording_ended()
    {
        var path = Path.Combine(_folder, "live.pcrec");
        var recorder = new SessionRecorder(_clock);
        await recorder.StartAsync(path);
        _service.Recorder = recorder;

        foreach (var lap in new[] { 1, 2, 3 }) _service.OnSimHub(SimHubJson.Game(lap), null, _clock.UtcNow);
        _service.ProcessPending();
        _service.Recorder = null;
        await recorder.StopAsync();

        // Driven live after the recording stopped: not part of the replay.
        _service.OnSimHub(SimHubJson.Game(9), null, _clock.UtcNow);
        _service.ProcessPending();
        Assert.Equal(9, _service.Current.Player!.CurrentLap);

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

        Assert.Equal(3, _service.Current.Player!.CurrentLap);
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
        _service.ProcessPending();

        Assert.Equal(0, _service.Stats.SnapshotsTotal);
        Assert.Null(_service.Current.Session);

        // Replayed input is processed, but never reaches the recorder.
        input.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.ProcessPending();

        Assert.NotNull(_service.Current.Session);
        Assert.Equal(1, _service.Stats.SnapshotsTotal);

        _service.EndReplay();
        _service.Recorder = null;
        await recorder.StopAsync();
        Assert.Equal(0, await CountEvents(path));

        // Live input resumes; the replay input no longer gets through.
        input.OnSimHub(SimHubJson.Game(7), null, _clock.UtcNow);
        _service.OnSimHub(SimHubJson.Game(6), null, _clock.UtcNow);
        _service.ProcessPending();
        Assert.Equal(6, _service.Current.Player!.CurrentLap);
    }

    [Fact]
    public void Begin_replay_resets_the_race_state()
    {
        _service.OnSimHub(Telemetry(), null, _clock.UtcNow);
        _service.ProcessPending();
        Assert.NotNull(_service.Current.Session);

        _service.BeginReplay();
        _service.ProcessPending();
        _service.EndReplay();

        Assert.Null(_service.Current.Session);
        Assert.Null(_service.Current.Player);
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
    }
}
