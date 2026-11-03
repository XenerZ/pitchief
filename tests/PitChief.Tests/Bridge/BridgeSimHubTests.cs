using System.IO.Compression;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core.Race;
using PitChief.Tests.Fakes;
using PitChief.Tests.SimHub;

namespace PitChief.Tests.Bridge;

/// <summary>The bridge fed by SimHub: raw responses become race state; recordings keep and replay them.</summary>
public sealed class BridgeSimHubTests : IAsyncDisposable
{
    private static readonly string Game = SimHubParserTests.Fixture("ac-track.gamedata.json");
    private static readonly string Field = SimHubParserTests.Fixture("ac-track.leaderboard.json");

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 2, 21, 0, 0, TimeSpan.Zero));
    private readonly FakeSimDataSource _source = new();
    private readonly BridgeService _service;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public BridgeSimHubTests()
    {
        Directory.CreateDirectory(_folder);
        _service = new BridgeService(new NullShm(), new RaceStateBuilder(_clock, new FuelStrategy()),
            new RadioLog(), _clock, _source);
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class NullShm : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    private sealed class Sink : IBridgeInput
    {
        public List<(string Game, string? Field)> SimHub { get; } = [];


        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot) { }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt) => SimHub.Add((gameData, leaderboard));
    }

    [Fact]
    public void Simhub_response_becomes_race_state_with_drivers()
    {
        _service.OnSimHub(Game, Field, _clock.UtcNow);
        _service.ProcessPending();

        Assert.Equal(6, _service.Current.Drivers.Count);
        Assert.Equal("ks_monza66-junior", _service.Current.Session!.Track);
        Assert.True(_service.Current.InSession);
        Assert.Equal(1, _service.Stats.SnapshotsTotal);
    }

    [Fact]
    public async Task Started_bridge_starts_the_source_and_takes_its_responses()
    {
        await _service.StartAsync(CancellationToken.None);
        Assert.True(_source.Started);

        _source.Raise(Game, Field, _clock.UtcNow);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_service.Current.Drivers.Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(6, _service.Current.Drivers.Count);
    }

    [Fact]
    public void Unparseable_response_counts_a_failure_and_keeps_state()
    {
        _service.OnSimHub(Game, Field, _clock.UtcNow);
        _service.OnSimHub("{}", null, _clock.UtcNow);
        _service.ProcessPending();

        Assert.Equal(1, _service.Stats.ParseFailures);
        Assert.Equal(6, _service.Current.Drivers.Count);
    }

    [Fact]
    public void Source_state_and_hz_are_exposed()
    {
        _source.State = SimSourceState.Live;
        _source.UpdateHz = 10;
        _source.LastLatency = TimeSpan.FromMilliseconds(1);

        Assert.Equal(SimSourceState.Live, _service.SourceState);
        Assert.Equal(10, _service.SourceHz);
        Assert.Equal(TimeSpan.FromMilliseconds(1), _service.SourceLatency);
    }

    [Fact]
    public async Task Recording_round_trips_simhub_and_shm_events()
    {
        var path = Path.Combine(_folder, "r.pcrec");
        await using (var recorder = new SessionRecorder(_clock))
        {
            await recorder.StartAsync(path);
            recorder.OnSimHub(Game, Field, _clock.UtcNow);
            recorder.OnSharedMemory(null);
            recorder.OnSimHub(Game, null, _clock.UtcNow);
            await recorder.StopAsync();
        }

        var sink = new Sink();
        var count = await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None);

        Assert.Equal(3, count);
        Assert.Equal([(Game, (string?)Field), (Game, null)], sink.SimHub);
    }

    [Fact]
    public async Task Legacy_mqtt_events_are_skipped_and_counted()
    {
        // A recording from before SimHub: CrewChief MQTT telemetry next to shared memory.
        var path = Path.Combine(_folder, "old.pcrec");
        await using (var output = new StreamWriter(new GZipStream(File.Create(path), CompressionLevel.Fastest)))
        {
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(0, RecordedEvent.MqttKind, "crewchief/x", "{}")));
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(10, RecordedEvent.SharedMemoryKind, null, "null")));
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(20, RecordedEvent.MqttKind, "crewchief/x", "{}")));
        }

        var replayer = new SessionReplayer();
        Assert.Equal(1, await replayer.ReplayAsync(path, new Sink(), 0, CancellationToken.None));
        Assert.Equal(2, replayer.SkippedLegacy);
    }

    [Fact]
    public async Task Capture_tool_recordings_replay()
    {
        // tools/SimHubCapture writes gzipped RecordedEvent lines: game data, then the field with the same time.
        var path = Path.Combine(_folder, "simhub-ac.pcrec.gz");
        await using (var output = new StreamWriter(new GZipStream(File.Create(path), CompressionLevel.Fastest)))
        {
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(0, RecordedEvent.SimHubKind, null, Game)));
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(0, RecordedEvent.SimHubLeaderboardKind, null, Field)));
            await output.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(new RecordedEvent(100, RecordedEvent.SimHubKind, null, Game)));
        }

        var sink = new Sink();
        Assert.Equal(2, await new SessionReplayer().ReplayAsync(path, sink, 0, CancellationToken.None));
        Assert.Equal([(Game, (string?)Field), (Game, null)], sink.SimHub);
    }
}
