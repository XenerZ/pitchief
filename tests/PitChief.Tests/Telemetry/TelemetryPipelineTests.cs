using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.SimHub;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Tests.TestSupport;
using Xunit.Abstractions;

namespace PitChief.Tests.Telemetry;

/// <summary>
/// End to end on the real AC Monza 66 junior SimHub recording (step 0): SessionReplayer -> BridgeService (replay mode) -> race-state stream ->
/// TelemetryService -> LapAnalyzer, with a SQLite store in a temp directory.
/// </summary>
public sealed class TelemetryPipelineTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-pipeline-" + Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Replaying_simhub_recording_through_bridge_and_service_yields_laps_and_corners()
    {
        var path = SimHubRecording.PathOf(SimHubRecording.Ac);
        var clock = new SystemClock();
        var (recorded, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac);

        await using var bridge = new BridgeService(
            new MqttBrokerHost(clock), new NullSharedMemory(), new RaceStateBuilder(clock, new FuelStrategy()), new RadioLog(), clock);
        await bridge.StartAsync(0, CancellationToken.None);

        var store = new SqliteTelemetryStore(Path.Combine(_dir, "sessions.db"), clock);
        try
        {
            await using var service = new TelemetryService(
                new PassThroughStream(bridge), () => bridge.IsReplaying, store, new LapAnalyzer(), clock,
                NullLogger<TelemetryService>.Instance);

            var summaries = new List<LapSummary>();
            var gate = new object();
            var changed = new SemaphoreSlim(0);
            service.Changed += () =>
            {
                // Raised on the service's queue thread right after LastSummary is set: no summary can be missed.
                if (service.LastSummary is { } s)
                    lock (gate)
                        if (summaries.All(x => x.Number != s.Number)) summaries.Add(s);
                changed.Release();
            };
            await service.StartAsync(CancellationToken.None);

            var input = bridge.BeginReplay();
            var tee = new TeeInput(input);
            try
            {
                await new SessionReplayer().ReplayAsync(path, tee, 0, CancellationToken.None);
            }
            finally
            {
                bridge.EndReplay();
            }

            // A summary exists only for laps with coverage >= 85%; the expected set is derived from the recording itself.
            var expected = recorded.Where(l => l.Coverage >= TelemetryService.AnalysisCoverage).Select(l => l.Number).ToList();
            Assert.True(expected.Count >= 2, $"recording has {expected.Count} qualifying laps");
            await WaitUntilAsync(() => { lock (gate) return expected.All(n => summaries.Any(s => s.Number == n)); }, changed);

            LapSummary[] result;
            lock (gate) result = [.. summaries.OrderBy(s => s.Number)];
            foreach (var s in result)
                output.WriteLine($"lap {s.Number}: {s.LapTimeSeconds:F3}s corners {s.Corners.Count} diff {s.DiffToReferenceSeconds}");

            Assert.Equal(expected, result.Select(s => s.Number).ToList());
            Assert.True(result.Length >= 2);

            // Lap times agree with the game's own LastLapTime (reported once the next lap runs); the full laps of the
            // recording are 1:02.441 / 1:13.662 territory (step 0 doc).
            foreach (var s in result.Where(s => tee.PreviousLapTimes.ContainsKey(s.Number + 1)))
            {
                var gameTime = tee.PreviousLapTimes[s.Number + 1];
                Assert.InRange(s.LapTimeSeconds, gameTime - 0.05, gameTime + 0.05);
                Assert.Null(s.Lap); // replay: nothing saved
            }

            Assert.Contains(result, s => Math.Abs(s.LapTimeSeconds - 62.441) < 0.05);

            // Corner map: from the second analysed lap on there is a reference, so corners exist and sit on the track.
            var last = result[^1];
            Assert.NotEmpty(last.Corners);
            var reference = recorded.Where(l => !l.Pit && l.Coverage >= 0.95).OrderBy(l => l.LapTimeSeconds).First();
            var apexes = last.Corners.Select(c => reference.Points[c.ApexIndex].Distance).ToArray();
            output.WriteLine("apexes: " + string.Join(", ", apexes.Select(a => a.ToString("F0"))));
            Assert.All(apexes, a => Assert.InRange(a, 0, reference.TrackLength));

            // Replay never writes.
            Assert.Empty(await store.GetSessionsAsync(CancellationToken.None));
            Assert.Equal(0, CountLaps(Path.Combine(_dir, "sessions.db")));
        }
        finally
        {
            await store.DisposeAsync();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, SemaphoreSlim signal)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!condition())
            await signal.WaitAsync(cts.Token); // OperationCanceledException = timeout
    }

    private static long CountLaps(string db)
    {
        using var connection = new SqliteConnection($"Data Source={db};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM laps";
        return (long)command.ExecuteScalar()!;
    }

    private sealed class NullSharedMemory : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    /// <summary>The bridge's race-state stream without its lifetime (as in CompositionRoot).</summary>
    private sealed class PassThroughStream(IRaceStateStream inner) : IRaceStateStream
    {
        public RaceState Current => inner.Current;

        public IDisposable Subscribe(Action<RaceState> onState, double maxHz) => inner.Subscribe(onState, maxHz);
    }

    /// <summary>Forwards to the bridge and notes the game's LastLapTime per CurrentLap.</summary>
    private sealed class TeeInput(IBridgeInput inner) : IBridgeInput
    {
        public Dictionary<int, double> PreviousLapTimes { get; } = [];

        public void OnMqtt(MqttInbound inbound) => inner.OnMqtt(inbound);

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
        {
            if (SimHubParser.Parse(gameData, leaderboard, receivedAt).Snapshot?.Player is { CurrentLap: { } lap, LastLapTime: > 0 } p)
                PreviousLapTimes[lap] = p.LastLapTime!.Value;
            inner.OnSimHub(gameData, leaderboard, receivedAt);
        }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot) => inner.OnSharedMemory(snapshot);
    }
}
