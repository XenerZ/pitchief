using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Comparison;

public sealed class FieldLapResamplerTests
{
    private const double Length = 3000;

    /// <summary>50 m/s, a sample every 10 m from <paramref name="from"/> to <paramref name="to"/>, skipping (skipFrom, skipTo).</summary>
    private static List<FieldSample> Path(double from = 0, double to = Length, double skipFrom = -1, double skipTo = -1)
    {
        var path = new List<FieldSample>();
        for (var d = from; d <= to; d += 10)
            if (d <= skipFrom || d >= skipTo) path.Add(new FieldSample((float)d, (float)(d / 50), (float)d, (float)(-d), 50));
        return path;
    }

    [Fact]
    public void Constant_speed_path_maps_onto_the_grid()
    {
        var points = FieldLapResampler.Resample(Path(), 60, Length);

        Assert.Equal(RecordedLap.PointCount, points.Count);
        var mid = points[250];
        Assert.Equal(250 * Length / RecordedLap.PointCount, mid.Distance, 2);
        Assert.Equal(mid.Distance / 50, mid.Time, 2);
        Assert.Equal(180, mid.SpeedKmh, 1);
        Assert.Equal(mid.Distance, mid.X, 1);
        Assert.True(float.IsNaN(mid.Throttle) && float.IsNaN(mid.Brake) && float.IsNaN(mid.Gear) && float.IsNaN(mid.Steering));
    }

    [Fact]
    public void Grid_starts_at_zero_and_ends_at_the_lap_time()
    {
        // The recorder's first sample comes after the line and its last one before it.
        var points = FieldLapResampler.Resample(Path(5, 2995), 60, Length);

        Assert.Equal(0, points[0].Distance);
        Assert.Equal(0, points[0].Time, 3);
        Assert.Equal(Length * 499 / 500, points[^1].Distance, 2);   // the player's grid: i × L / 500
        Assert.Equal(60.0 * 499 / 500, points[^1].Time, 2);
        Assert.Equal(0.12, points[1].Time, 2);   // 6 m at 50 m/s, from the samples, not the clamped ends
    }

    [Fact]
    public void Hole_longer_than_three_percent_becomes_nan()
    {
        var points = FieldLapResampler.Resample(Path(skipFrom: 1000, skipTo: 1200), 60, Length);

        var inHole = points.Where(p => p.Distance is > 1010 and < 1190).ToList();
        Assert.NotEmpty(inHole);
        Assert.All(inHole, p => Assert.True(float.IsNaN(p.Time) && float.IsNaN(p.X)));
        Assert.All(points.Where(p => p.Distance is < 990 or > 1210), p => Assert.True(float.IsFinite(p.Time)));

        // A short hole (60 m = 2 %) is interpolated over.
        var short_ = FieldLapResampler.Resample(Path(skipFrom: 1000, skipTo: 1060), 60, Length);
        Assert.All(short_, p => Assert.True(float.IsFinite(p.Time)));
    }

    [Fact]
    public void Comparable_lap_reports_map_and_coverage()
    {
        var points = FieldLapResampler.Resample(Path(skipFrom: 1000, skipTo: 1300), 60, Length);
        var lap = new ComparableLap(ComparableSource.FieldLap, 7, 3, "Frison", "ks_mazda_mx5_cup", null, 2, 60,
            PitChief.Core.Race.SectorTimes.Empty, true, points);

        Assert.True(lap.HasMap);
        Assert.InRange(lap.Coverage, 0.88, 0.92);
    }

    [Theory]
    [InlineData(SimHubRecording.AcField)]
    [InlineData(SimHubRecording.LmuField)]
    public async Task Ac_and_lmu_rival_laps_resample_to_their_lap_time(string fixture)
    {
        var snapshots = await SimHubRecording.SnapshotsAsync(fixture);
        var length = snapshots.First(s => s.Session.TrackLength is > 0).Session.TrackLength!.Value;
        var recorder = new FieldRecorder(new SectorBoundaries());
        var key = new SessionKey("Bart", 1000, "G", "T", "C", "Race");
        var laps = snapshots.SelectMany(s => recorder.OnSnapshot(key, s))
            .Where(l => !l.Flags.HasFlag(FieldLapFlags.Partial) && l.LapTimeSeconds is not null)
            .ToList();
        Assert.NotEmpty(laps);

        foreach (var lap in laps)
        {
            var points = FieldLapResampler.Resample(lap.Path, lap.LapTimeSeconds!.Value, length);
            var comparable = new ComparableLap(ComparableSource.FieldLap, 0, 0, lap.Driver.Name, lap.Driver.Car ?? "", null,
                lap.Number, lap.LapTimeSeconds.Value, lap.Sectors, true, points);
            Assert.InRange(lap.LapTimeSeconds.Value - points[^1].Time, -0.05, 0.5);   // one step (≤ 11 m) short of the line; path clock vs game time ±0.05 s
            Assert.True(comparable.Coverage >= 0.85, $"{lap.Driver.Name} lap {lap.Number}: coverage {comparable.Coverage:0.00}");
            Assert.True(comparable.HasMap);
        }
    }

    [Fact]
    public void Missing_sample_speed_comes_from_the_lap_clock()
    {
        // A path without speed (no coordinates and no game speed): 50 m/s from the times.
        var path = Path().Select(s => s with { SpeedMs = float.NaN }).ToList();

        var points = FieldLapResampler.Resample(path, 60, Length);

        Assert.All(points.Skip(5).SkipLast(5), p => Assert.Equal(180, p.SpeedKmh, 0));
    }
}
