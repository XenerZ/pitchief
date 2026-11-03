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

        // AC Monza 66 junior (step 0): the first chicane and the slow corner before the back straight.
        Assert.Equal(2, first.Corners.Count);
        Assert.Equal(first.Corners, second.Corners);
    }

    private static async Task<(RecordedLap Lap, IReadOnlyList<Corner> Corners)> BestFullLapCornersAsync()
    {
        var (laps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac);
        var best = laps.Where(l => !l.Pit && l.Coverage >= 0.95).OrderBy(l => l.LapTimeSeconds).First();
        return (best, CornerDetector.Detect(best.Points));
    }
}
