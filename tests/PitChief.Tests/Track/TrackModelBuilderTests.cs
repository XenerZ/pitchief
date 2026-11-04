using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Track;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Track;

public sealed class TrackModelBuilderTests
{
    private const int N = RecordedLap.PointCount;
    private const double R = 400;
    private static readonly double Length = 2 * Math.PI * R;

    /// <summary>A counter-clockwise circle on the grid, <paramref name="offset"/> metres outside radius R.</summary>
    private static List<LapPoint> Circle(double offset, double lapTime = 80, bool positions = true)
        => [.. Enumerable.Range(0, N).Select(i =>
        {
            var a = 2 * Math.PI * i / N;
            var r = R + offset;
            return new LapPoint((float)(i * Length / N), (float)(lapTime * i / N), 150, float.NaN, float.NaN, float.NaN, float.NaN,
                positions ? (float)(r * Math.Cos(a)) : float.NaN, positions ? (float)(r * Math.Sin(a)) : float.NaN);
        })];

    private static ComparableLap Lap(string driver, double time, int number = 1)
        => new(ComparableSource.FieldLap, number, 1, driver, "ks_mazda_mx5_cup", null, number, time, SectorTimes.Empty, true, Circle(0, time));

    private static double Radius(EdgePoint p) => Math.Sqrt(p.X * p.X + p.Z * p.Z);

    [Fact]
    public void Corridor_edges_enclose_the_driven_lines()
    {
        var laps = Enumerable.Range(-4, 9).Select(k => (IReadOnlyList<LapPoint>)Circle(k * 0.75)).ToList();

        var corridor = TrackModelBuilder.Corridor(laps, Length);

        Assert.NotNull(corridor);
        Assert.Equal(TrackGeometrySource.Laps, corridor!.Source);
        Assert.Equal(N, corridor.Line.Count);
        for (var i = 0; i < N; i += 50)
        {
            Assert.Equal(R, Math.Sqrt(corridor.Line[i].X * corridor.Line[i].X + corridor.Line[i].Z * corridor.Line[i].Z), 0.1);
            // Counter-clockwise: the right side (normal (-tz, tx)) is inside the circle.
            Assert.Equal(R - 3.5, Radius(corridor.Right[i]), 0.3);
            Assert.Equal(R + 3.5, Radius(corridor.Left[i]), 0.3);
        }
    }

    [Fact]
    public void Corridor_needs_three_laps_with_positions()
    {
        Assert.Null(TrackModelBuilder.Corridor([Circle(0), Circle(1)], Length));
        Assert.Null(TrackModelBuilder.Corridor([Circle(0, positions: false), Circle(1, positions: false), Circle(2, positions: false)], Length));
    }

    [Fact]
    public void Ai_reference_is_the_median_of_one_lap_per_driver()
    {
        var ai = TrackModelBuilder.AiReference([Lap("Frison", 80), Lap("Fabre", 82), Lap("Moyson", 90), Lap("Frison", 79, 2)], Length);

        Assert.NotNull(ai);
        Assert.Equal(ComparableSource.AiLine, ai!.Source);
        Assert.Equal(82, ai.LapTimeSeconds, 3);
        Assert.Equal(N, ai.Points.Count);
        for (var i = 1; i < N; i++) Assert.True(ai.Points[i].Time >= ai.Points[i - 1].Time);
        Assert.True(float.IsNaN(ai.Points[10].Brake));
    }

    [Fact]
    public void Ai_reference_needs_three_drivers()
        => Assert.Null(TrackModelBuilder.AiReference([Lap("Frison", 80), Lap("Fabre", 82), Lap("Frison", 79, 2)], Length));

    [Fact]
    public async Task Lmu_rivals_corridor_covers_the_field()
    {
        var snapshots = await SimHubRecording.SnapshotsAsync(SimHubRecording.LmuField);
        var length = snapshots.First(s => s.Session.TrackLength is > 0).Session.TrackLength!.Value;
        var recorder = new FieldRecorder(new SectorBoundaries());
        var key = new SessionKey("Bart", 1000, "G", "T", "C", "Race");
        var laps = snapshots.SelectMany(s => recorder.OnSnapshot(key, s))
            .Where(l => !l.Flags.HasFlag(FieldLapFlags.Partial) && l.LapTimeSeconds is not null)
            .Select(l => (IReadOnlyList<LapPoint>)FieldLapResampler.Resample(l.Path, l.LapTimeSeconds!.Value, length))
            .ToList();
        Assert.True(laps.Count >= 3);

        var corridor = TrackModelBuilder.Corridor(laps, length)!;

        var inside = 0;
        var total = 0;
        foreach (var lap in laps)
        {
            for (var i = 0; i < N; i++)
            {
                var p = lap[i];
                if (!float.IsFinite(p.X) || !float.IsFinite(corridor.Left[i].X)) continue;
                var (nx, nz) = Normal(corridor, i);
                var off = Offset(corridor.Line[i], p.X, p.Z, nx, nz);
                var right = Offset(corridor.Line[i], corridor.Right[i].X, corridor.Right[i].Z, nx, nz);
                var left = Offset(corridor.Line[i], corridor.Left[i].X, corridor.Left[i].Z, nx, nz);
                total++;
                if (off <= right + 1e-3 && off >= left - 1e-3) inside++;
            }
        }
        Assert.True(inside >= 0.98 * total, $"{inside} of {total} points inside");
    }

    private static (double X, double Z) Normal(TrackGeometry g, int i)
    {
        var a = g.Line[(i - 1 + N) % N];
        var b = g.Line[(i + 1) % N];
        var (tx, tz) = (b.X - a.X, b.Z - a.Z);
        var t = Math.Sqrt(tx * tx + tz * tz);
        return (-tz / t, tx / t);
    }

    private static double Offset(TrackPoint line, double x, double z, double nx, double nz) => (x - line.X) * nx + (z - line.Z) * nz;
}
