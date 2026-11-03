using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Telemetry;

public class LapAnalyzerTests
{
    private const int N = RecordedLap.PointCount;
    private static readonly LapAnalyzer Analyzer = new();

    /// <summary>1 m per point. Brake from <paramref name="brakeStart"/> to the apex (100), throttle from <paramref name="throttleStart"/>.</summary>
    private static List<LapPoint> Lap(
        int brakeStart = 90, int throttleStart = 110, float apexSpeed = 80f, Func<int, float>? time = null)
    {
        var list = new List<LapPoint>(N);
        for (var i = 0; i < N; i++)
        {
            var speed = 150f - (70f * Math.Max(0f, 1f - Math.Abs(i - 100) / 20f)) + (apexSpeed - 80f) * Math.Max(0f, 1f - Math.Abs(i - 100) / 5f);
            list.Add(new LapPoint(
                i, time?.Invoke(i) ?? i * 0.1f, speed,
                i >= throttleStart || i < brakeStart ? 1f : 0.2f,
                i >= brakeStart && i < 100 ? 0.7f : 0f,
                4, 0, 0, 0));
        }

        return list;
    }

    private static readonly Corner Z1 = new(1, 100, 88, 115);

    [Fact]
    public void Delta_is_time_difference_per_point()
    {
        var a = Lap(time: i => i * 0.1f + 0.002f * i);
        var b = Lap();

        var result = Analyzer.Compare(a, b, []);

        Assert.Equal(N, result.Delta.Count);
        Assert.Equal(0, result.Delta[0], 6);
        Assert.Equal(0.002 * 250, result.Delta[250], 3);
        Assert.Equal(0.002 * 499, result.Delta[499], 3);
    }

    [Fact]
    public void Corner_loss_is_delta_growth_from_entry_to_exit()
    {
        // A loses 0.3 s between points 90 and 110 only.
        var a = Lap(time: i => i * 0.1f + (i < 90 ? 0f : i > 110 ? 0.3f : (i - 90) * 0.015f));
        var b = Lap();

        var result = Analyzer.Compare(a, b, [Z1]);

        var c = Assert.Single(result.Corners);
        // entry 88 (delta 0) to exit 115 (delta 0.3)
        Assert.Equal(0.3, c.TimeLossSeconds, 3);
    }

    [Fact]
    public void Corner_loss_across_the_line_includes_the_lap_boundary()
    {
        // Corner from 490 to 10; A is 0.2 s slower at the end of the lap vs the start (delta 0 at index 0).
        var a = Lap(time: i => i * 0.1f + (i < 480 ? 0f : 0.2f * (i - 480) / 19f));
        var b = Lap();
        var corner = new Corner(1, 0, 490, 10);

        var result = Analyzer.Compare(a, b, [corner]);

        // delta[490] = 0.2*10/19, delta[499] = 0.2; loss = delta[10] + delta[499] - delta[490]
        Assert.Equal(0.2 - 0.2 * 10 / 19, result.Corners[0].TimeLossSeconds, 3);
    }

    [Fact]
    public void Comments_follow_thresholds()
    {
        var reference = Lap();

        var brakes12 = Analyzer.Compare(Lap(brakeStart: 78), reference, [Z1]).Corners[0];
        Assert.Equal(12, brakes12.BrakePointDiffMeters);
        var brake = Assert.Single(brakes12.Comments);
        Assert.Equal(CornerCommentKind.BrakesEarlier, brake.Kind);
        Assert.Equal(12, brake.Amount);

        var brakes7 = Analyzer.Compare(Lap(brakeStart: 83), reference, [Z1]).Corners[0];
        Assert.Equal(7, brakes7.BrakePointDiffMeters);
        Assert.Empty(brakes7.Comments);

        var slower = Analyzer.Compare(Lap(apexSpeed: 76f), reference, [Z1]).Corners[0];
        Assert.Equal(-4, slower.ApexSpeedDiffKmh, 3);
        var apex = Assert.Single(slower.Comments);
        Assert.Equal(CornerCommentKind.SlowerAtApex, apex.Kind);
        Assert.Equal(4, apex.Amount, 3);

        var late = Analyzer.Compare(Lap(throttleStart: 119), reference, [Z1]).Corners[0];
        Assert.Equal(9, late.ThrottlePointDiffMeters);
        var thr = Assert.Single(late.Comments);
        Assert.Equal(CornerCommentKind.LaterOnThrottle, thr.Kind);
        Assert.Equal(9, thr.Amount);

        var exit = Analyzer.Compare(Lap(time: i => i * 0.1f + (i >= 105 ? 0.06f : 0f)), reference, [Z1]).Corners[0];
        Assert.Equal(0.06, exit.TimeLossSeconds, 3);
        var loss = Assert.Single(exit.Comments);
        Assert.Equal(CornerCommentKind.LosesOnExit, loss.Kind);

        var same = Analyzer.Compare(Lap(), reference, [Z1]).Corners[0];
        Assert.Empty(same.Comments);
    }

    [Fact]
    public void Faster_lap_gets_negative_diffs_and_no_comments()
    {
        var c = Analyzer.Compare(Lap(brakeStart: 95, throttleStart: 105, apexSpeed: 85f), Lap(), [Z1]).Corners[0];

        Assert.Equal(-5, c.BrakePointDiffMeters);
        Assert.Equal(-5, c.ThrottlePointDiffMeters);
        Assert.True(c.ApexSpeedDiffKmh > 0);
        Assert.Empty(c.Comments);
    }

    [Fact]
    public void Missing_pedal_data_reads_the_points_from_speed()
    {
        // S3a (spec §2.3): a rival's lap has no pedals; both laps are then read from their speed, the same way.
        var noPedals = Lap().Select(p => p with { Brake = float.NaN, Throttle = float.NaN }).ToList();

        var c = Analyzer.Compare(noPedals, noPedals, [Z1]).Corners[0];

        Assert.Equal(0, c.BrakePointDiffMeters);
        Assert.Equal(0, c.ThrottlePointDiffMeters);
        Assert.Empty(c.Comments);
    }

    [Fact]
    public void Corners_are_sorted_by_loss_descending()
    {
        var a = Lap(time: i => i * 0.1f + (i >= 300 ? 0.4f : 0f) + (i >= 115 ? 0.1f : 0f));
        var b = Lap();
        var z2 = new Corner(2, 310, 290, 320);

        var result = Analyzer.Compare(a, b, [Z1, z2]);

        Assert.Equal([2, 1], result.Corners.Select(c => c.Corner.Number));
        Assert.True(result.Corners[0].TimeLossSeconds > result.Corners[1].TimeLossSeconds);
    }
}
