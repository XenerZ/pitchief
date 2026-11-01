using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Tests.TestSupport;
using Xunit.Abstractions;

namespace PitChief.Tests.Telemetry;

/// <summary>
/// End to end on the real Monza recording: SessionReplayer -> BridgeService (replay mode) -> race-state stream ->
/// TelemetryService -> LapAnalyzer, with a SQLite store in a temp directory.
/// </summary>
public sealed class TelemetryPipelineTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // Apexes of the 8 Monza corners (ruling R6), in metres from the start line.
    private static readonly double[] MonzaApexes = [955, 2324, 2578, 2842, 3970, 4315, 5132, 5282];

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
    public async Task Replaying_monza_recording_through_bridge_and_service_yields_laps_and_corners()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Recordings", "monza-3laps.pcrec");
        var clock = new SystemClock();
        var (recorded, _) = await MonzaRecording.ReplayAsync();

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

            // A summary exists only for laps with coverage >= 85%. Lap 2 is the partial first lap but still covers
            // enough, so laps 2, 3 and 4 qualify; the expected set is derived from the recording itself.
            var expected = recorded.Where(l => l.Coverage >= TelemetryService.AnalysisCoverage).Select(l => l.Number).ToList();
            Assert.True(expected.Count >= 2, $"recording has {expected.Count} qualifying laps");
            await WaitUntilAsync(() => { lock (gate) return expected.All(n => summaries.Any(s => s.Number == n)); }, changed);

            LapSummary[] result;
            lock (gate) result = [.. summaries.OrderBy(s => s.Number)];
            foreach (var s in result)
                output.WriteLine($"lap {s.Number}: {s.LapTimeSeconds:F3}s corners {s.Corners.Count} diff {s.DiffToReferenceSeconds}");

            Assert.Equal(expected, result.Select(s => s.Number).ToList());
            Assert.True(result.Length >= 2);

            // Lap times agree with the game's own LapTimePrevious (reported in the frames of the next lap).
            foreach (var s in result)
            {
                Assert.True(tee.PreviousLapTimes.TryGetValue(s.Number + 1, out var gameTime), $"no LapTimePrevious for lap {s.Number}");
                Assert.InRange(s.LapTimeSeconds, gameTime - 0.05, gameTime + 0.05);
                Assert.Null(s.Lap); // replay: nothing saved
            }

            // Corner map. The map follows the session-best lap, so it grows with the session: lap 2 is the partial first lap (never
            // a reference) and has no map yet; lap 3 is the first reference candidate (its own, noisier trace gives a
            // few extra minima); from lap 4 on the map is the 8 Monza corners (ruling R6), apexes where the track says.
            Assert.Empty(result[0].Corners);
            Assert.InRange(result[1].Corners.Count, MonzaApexes.Length, 10);
            var last = result[^1];
            Assert.Equal(MonzaApexes.Length, last.Corners.Count);
            var reference = recorded.Where(l => !l.Pit && l.Coverage >= 0.95).OrderBy(l => l.LapTimeSeconds).First();
            var apexes = last.Corners.Select(c => reference.Points[c.ApexIndex].Distance).ToArray();
            output.WriteLine("apexes: " + string.Join(", ", apexes.Select(a => a.ToString("F0"))));
            for (var i = 0; i < MonzaApexes.Length; i++)
                Assert.InRange(apexes[i], MonzaApexes[i] - 25, MonzaApexes[i] + 25);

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

    /// <summary>Forwards to the bridge and notes the game's LapTimePrevious per CurrentLap.</summary>
    private sealed class TeeInput(IBridgeInput inner) : IBridgeInput
    {
        public Dictionary<int, double> PreviousLapTimes { get; } = [];

        public void OnMqtt(MqttInbound inbound)
        {
            if (TelemetryMessageParser.TryParse(inbound, out var message))
            {
                var frame = TelemetryFrame.From(message);
                if (frame.CurrentLap is { } lap && frame.LapTimePrevious is > 0)
                    PreviousLapTimes[lap] = frame.LapTimePrevious.Value;
            }

            inner.OnMqtt(inbound);
        }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot) => inner.OnSharedMemory(snapshot);
    }
}
