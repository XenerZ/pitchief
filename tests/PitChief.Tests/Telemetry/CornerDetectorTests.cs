using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Telemetry;

public class CornerDetectorTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int N = RecordedLap.PointCount;

    /// <summary>Builds a 500-point lap: base speed 200 km/h with triangular dips (centre, depth).</summary>
    private static List<LapPoint> Lap(
        (int Centre, float Depth)[] dips,
        Func<int, float>? brake = null,
        Func<int, float>? throttle = null)
    {
        var list = new List<LapPoint>(N);
        for (var i = 0; i < N; i++)
        {
            var speed = 200f;
            foreach (var (c, depth) in dips)
            {
                var d = Math.Min(Math.Abs(i - c), N - Math.Abs(i - c));
                speed = Math.Min(speed, 200f - depth * Math.Max(0f, 1f - d / 20f));
            }

            list.Add(new LapPoint(
                i * 11.6f, i * 0.2f, speed,
                throttle?.Invoke(i) ?? float.NaN, brake?.Invoke(i) ?? float.NaN,
                float.NaN, float.NaN, 0, 0));
        }

        return list;
    }

    [Fact]
    public void Detects_speed_minima_with_20kmh_drop()
    {
        var corners = CornerDetector.Detect(Lap([(100, 60f), (250, 25f), (400, 15f)]));

        Assert.Equal(2, corners.Count);
        Assert.Equal([100, 250], corners.Select(c => c.ApexIndex));
    }

    [Fact]
    public void Corners_are_numbered_from_the_line_in_order()
    {
        var corners = CornerDetector.Detect(Lap([(400, 40f), (60, 40f), (250, 40f)]));

        Assert.Equal([1, 2, 3], corners.Select(c => c.Number));
        Assert.Equal([60, 250, 400], corners.Select(c => c.ApexIndex));
    }

    [Fact]
    public void Corner_across_the_line_is_detected_once()
    {
        // Dip centred on the line: indices 495..4 are all slower than the rest.
        var corners = CornerDetector.Detect(Lap([(499, 50f)]));

        Assert.Single(corners);
        var apex = corners[0].ApexIndex;
        Assert.True(apex >= 495 || apex <= 4, $"apex {apex}");
    }

    [Fact]
    public void Entry_is_first_brake_over_0_10_before_apex_exit_first_throttle_0_80_after()
    {
        var corners = CornerDetector.Detect(Lap(
            [(100, 60f)],
            brake: i => i is >= 88 and < 100 ? 0.6f : i == 60 ? 0.9f : 0f,
            throttle: i => i < 115 ? 0.3f : 1f));

        var c = Assert.Single(corners);
        Assert.Equal(88, c.EntryIndex);
        Assert.Equal(115, c.ExitIndex);
    }

    [Fact]
    public void Without_pedal_data_range_is_plus_minus_30_points()
    {
        var c = Assert.Single(CornerDetector.Detect(Lap([(100, 60f)])));

        Assert.Equal(70, c.EntryIndex);
        Assert.Equal(130, c.ExitIndex);
    }

    [Fact]
    public void Range_wraps_cyclically_across_the_line()
    {
        var c = Assert.Single(CornerDetector.Detect(Lap([(10, 60f)])));

        Assert.Equal(N - 20, c.EntryIndex);
        Assert.Equal(40, c.ExitIndex);
    }

    /// <summary>
    /// A closed circuit from a list of (length m, total heading change °) pieces, one point every 10 m, constant
    /// speed (no braking anywhere): only the geometry tells where the corners are. Closure drift is spread over the lap.
    /// </summary>
    private static List<LapPoint> Circuit(params (double Length, double Turn)[] pieces)
    {
        var rate = new List<double>();
        foreach (var (length, turn) in pieces)
            for (var k = 0; k < (int)(length / 10); k++) rate.Add(turn / (length / 10));
        Assert.Equal(N, rate.Count);

        var xs = new double[N]; var zs = new double[N];
        double x = 0, z = 0, h = 0;
        for (var i = 0; i < N; i++)
        {
            xs[i] = x; zs[i] = z;
            h += rate[i] * Math.PI / 180;
            x += 10 * Math.Cos(h); z += 10 * Math.Sin(h);
        }
        var list = new List<LapPoint>(N);
        for (var i = 0; i < N; i++)
        {
            var f = (double)i / N;
            list.Add(new LapPoint(i * 10f, i * 0.2f, 150f, float.NaN, float.NaN, float.NaN, float.NaN,
                (float)(xs[i] - x * f), (float)(zs[i] - z * f)));
        }
        return list;
    }

    [Fact]
    public void Corners_taken_flat_out_are_found_from_the_track_shape()
    {
        // A stadium with a chicane on the back straight: 4 corners although the speed never drops.
        var lap = Circuit((900, 0), (500, 180), (900, 0), (100, 40), (100, -40), (900, 0), (500, 180), (1100, 0));

        var corners = CornerDetector.Detect(lap);

        Assert.Equal([1, 2, 3, 4], corners.Select(c => c.Number));
        var apexes = corners.Select(c => lap[c.ApexIndex].Distance).ToList();
        Assert.InRange(apexes[0], 900, 1400);
        Assert.InRange(apexes[1], 2300, 2400);
        Assert.InRange(apexes[2], 2400, 2500);
        Assert.InRange(apexes[3], 3400, 3900);
        Assert.All(corners, c => Assert.True(c.EntryIndex != c.ApexIndex && c.ExitIndex != c.ApexIndex));
    }

    [Fact]
    public void Kinks_of_a_few_degrees_are_not_corners()
    {
        var lap = Circuit((900, 0), (500, 180), (900, 0), (100, 8), (100, -8), (900, 0), (500, 180), (1100, 0));

        Assert.Equal(2, CornerDetector.Detect(lap).Count);
    }

    [Fact]
    public void Apex_of_a_braked_corner_is_its_slowest_point()
    {
        var lap = Circuit((900, 0), (500, 180), (2000, 0), (500, 180), (1100, 0));
        for (var i = 0; i < N; i++)
        {
            var d = Math.Abs(i - 110);
            lap[i] = lap[i] with { SpeedKmh = 150f - 60f * Math.Max(0f, 1f - d / 20f) };
        }

        Assert.Equal(110, CornerDetector.Detect(lap)[0].ApexIndex);
    }

    [Fact]
    public async Task Recorded_best_lap_has_a_stable_corner_map()
    {
        var first = await BestFullLapCornersAsync();
        var second = await BestFullLapCornersAsync();

        output.WriteLine($"Monza corners: {first.Corners.Count} (lap {first.Lap.LapTimeSeconds:F3}s)");
        foreach (var c in first.Corners)
        {
            var dist = first.Lap.Points[c.ApexIndex].Distance;
            output.WriteLine($"Z{c.Number}: apex idx {c.ApexIndex} ({dist:F0} m) entry {c.EntryIndex} exit {c.ExitIndex}");
        }

        // AC Monza 66 junior: the chicane's right, left (flat out) and right, then the long last corner.
        Assert.Equal(4, first.Corners.Count);
        Assert.Equal(first.Corners, second.Corners);
    }

    private static async Task<(RecordedLap Lap, IReadOnlyList<Corner> Corners)> BestFullLapCornersAsync()
    {
        var (laps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac);
        var best = laps.Where(l => !l.Pit && l.Coverage >= 0.95).OrderBy(l => l.LapTimeSeconds).First();
        return (best, CornerDetector.Detect(best.Points));
    }
}
