using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Track;

public sealed class TrackDataServiceTests : IDisposable
{
    private const int N = RecordedLap.PointCount;
    private const double R = 300;
    private static readonly double Length = 2 * Math.PI * R;
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-track-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTelemetryStore _store = new();
    private readonly LogSink<TrackDataService> _log = new();
    private readonly AppSettingsStore _settings;

    public TrackDataServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _settings = new AppSettingsStore(Path.Combine(_dir, "pitchief.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private TrackDataService Service() => new(_store, _settings, () => null, _log);

    private static StoredSession Session(string game) => new(1, game, "ks_monza66-junior", "Mazda MX5 Cup", "Race", "Bart", At, At, 3, 62);

    private void PlayerLaps(int count)
    {
        _store.Sessions.Add(Session("LMU"));
        for (var k = 0; k < count; k++)
        {
            var id = 10 + k;
            _store.Laps[id] = new StoredLap(id, 1, k + 1, 62 + k, true, false, 1.0, At);
            _store.Points[id] = [.. Enumerable.Range(0, N).Select(i =>
            {
                var a = 2 * Math.PI * i / N;
                var r = R + k;
                return new LapPoint((float)(i * Length / N), (float)(62.0 * i / N), 150, 1, 0, 3, 0, (float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)));
            })];
        }
    }

    private string AcWithFile(bool broken = false)
    {
        var ac = Path.Combine(_dir, "ac");
        var file = Path.Combine(ac, "content", "tracks", "ks_monza66", "junior", "ai", "fast_lane.ai");
        FastLaneFile.Write(file, FastLaneFile.Circle(400, R), 5, 5);
        if (broken) File.WriteAllBytes(file, [7, 0, 0, 0, 9]);
        _settings.Save(new AppSettings { AssettoCorsaFolder = ac });
        return ac;
    }

    [Fact]
    public async Task Ac_session_takes_edges_and_ai_line_from_the_game_file()
    {
        AcWithFile();

        var data = await Service().GetAsync(Session("AssettoCorsa"), Length, CancellationToken.None);

        Assert.Equal(TrackGeometrySource.GameFile, data.Edges!.Source);
        Assert.Equal(400, data.AiLine!.Count);
        Assert.False(data.EdgesNeedMoreLaps);
    }

    [Fact]
    public async Task Broken_game_file_falls_back_to_laps()
    {
        AcWithFile(broken: true);
        PlayerLaps(3);
        _store.Sessions[0] = Session("AssettoCorsa");

        var data = await Service().GetAsync(Session("AssettoCorsa"), Length, CancellationToken.None);

        Assert.Equal(TrackGeometrySource.Laps, data.Edges!.Source);
        Assert.Null(data.AiLine);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("fast_lane.ai"));
    }

    [Fact]
    public async Task Corridor_is_saved_and_reused_until_new_laps_arrive()
    {
        PlayerLaps(3);
        var service = Service();

        var first = await service.GetAsync(Session("LMU"), Length, CancellationToken.None);
        var reads = _store.PointReads;
        var second = await service.GetAsync(Session("LMU"), Length, CancellationToken.None);

        Assert.NotNull(first.Edges);
        Assert.Equal(reads, _store.PointReads);              // the saved corridor, no lap read again
        Assert.Equal(3, _store.TrackModels[("LMU", "ks_monza66-junior")].LapsUsed);
        Assert.Equal(first.Edges!.Line, second.Edges!.Line);

        // One new lap (a live session): the saved corridor still serves; after RebuildAfterLaps new laps it is rebuilt.
        _store.Laps[20] = new StoredLap(20, 1, 9, 63, true, false, 1.0, At);
        _store.Points[20] = _store.Points[10];
        await service.GetAsync(Session("LMU"), Length, CancellationToken.None);
        Assert.Equal(3, _store.TrackModels[("LMU", "ks_monza66-junior")].LapsUsed);

        for (var k = 21; k < 20 + TrackDataService.RebuildAfterLaps; k++)
        {
            _store.Laps[k] = new StoredLap(k, 1, k, 63, true, false, 1.0, At);
            _store.Points[k] = _store.Points[10];
        }
        await service.GetAsync(Session("LMU"), Length, CancellationToken.None);
        Assert.Equal(3 + TrackDataService.RebuildAfterLaps, _store.TrackModels[("LMU", "ks_monza66-junior")].LapsUsed);
    }

    [Fact]
    public async Task Too_few_laps_say_edges_need_more_laps()
    {
        PlayerLaps(2);

        var data = await Service().GetAsync(Session("LMU"), Length, CancellationToken.None);

        Assert.Null(data.Edges);
        Assert.True(data.EdgesNeedMoreLaps);
    }
}
