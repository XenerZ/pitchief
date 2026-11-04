using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Telemetry;

public sealed class CoachTests
{
    private const int N = RecordedLap.PointCount;
    private const double L = 5000;

    /// <summary>A straight line on the grid, <paramref name="sideways"/> metres to the side between points 90 and 100.</summary>
    private static List<LapPoint> Lap(double sideways = 0, bool pedals = true)
        => [.. Enumerable.Range(0, N).Select(i => new LapPoint((float)(i * L / N), i * 0.2f, 150,
            pedals ? 1 : float.NaN, pedals ? 0 : float.NaN, 3, 0, (float)(i * L / N), i is >= 90 and <= 100 ? (float)sideways : 0))];

    private static Corner Turn(int number, int apex) => new(number, apex, apex - 10, apex + 10);

    private static CornerComparison Row(int number, int apex, double loss, double? brake = 0, double? throttle = 0, double apexKmh = 0)
        => new(Turn(number, apex), loss, brake, throttle, apexKmh, []);

    private static MiniSector Slice(int index, double diff)
        => new(index, index * L / 20, (index + 1) * L / 20, 10, 10 - diff, diff, 100, 100);

    private static IReadOnlyList<MiniSector> NoSlices => [.. Enumerable.Range(0, 20).Select(k => Slice(k, 0))];

    private static IReadOnlyList<CoachHint> Hints(IReadOnlyList<CornerComparison> rows, IReadOnlyList<MiniSector>? slices = null,
        List<LapPoint>? a = null, List<LapPoint>? b = null)
    {
        var lapA = a ?? Lap();
        var lapB = b ?? Lap();
        var markers = rows.Select(r => (SpeedMarkers.Find(lapA, r.Corner), (CornerMarkers?)SpeedMarkers.Find(lapB, r.Corner))).ToList();
        return Coach.Hints(new LapComparison(new double[N], rows), slices ?? NoSlices, lapA, lapB, markers);
    }

    [Fact]
    public void Brake_rule_wins_when_braking_earlier_costs_the_most()
    {
        var hint = Assert.Single(Hints([Row(3, 100, 0.21, brake: 12, apexKmh: -2)]));

        Assert.Equal(CoachRule.BrakeLater, hint.Rule);
        Assert.Equal(3, hint.CornerNumber);
        Assert.Equal(12, hint.Amount, 1);
        Assert.Equal(0.21, hint.LossSeconds, 3);
    }

    [Fact]
    public void Losses_below_five_hundredths_are_not_hints()
        => Assert.Empty(Hints([Row(1, 100, 0.049, brake: 20)], [.. Enumerable.Range(0, 20).Select(k => Slice(k, 0.04))]));

    [Fact]
    public void At_most_three_hints_largest_first()
    {
        var hints = Hints([Row(1, 50, 0.1, apexKmh: -5), Row(2, 150, 0.3, throttle: 15), Row(3, 250, 0.2, brake: 9), Row(4, 350, 0.08, apexKmh: -4)]);

        Assert.Equal([2, 3, 1], hints.Select(h => h.CornerNumber));
        Assert.Equal(CoachRule.ThrottleEarlier, hints[0].Rule);
    }

    [Fact]
    public void Mini_sector_covered_by_a_hinted_corner_is_not_repeated()
    {
        // Corner at point 100 (1000 m, range 900–1100 m) and slice 4 (1000–1250 m) lose; slice 4 is mostly the corner's.
        var slices = Enumerable.Range(0, 20).Select(k => Slice(k, k switch { 4 => 0.15, 15 => 0.12, _ => 0 })).ToList();
        slices[4] = new MiniSector(4, 950, 1150, 10, 9.85, 0.15, 100, 100);

        var hints = Hints([Row(2, 100, 0.2, brake: 10)], slices);

        Assert.Equal(2, hints.Count);
        Assert.Equal(2, hints[0].CornerNumber);
        Assert.Equal(15, hints[1].MiniSector);
        Assert.Equal(CoachRule.LostOnStraight, hints[1].Rule);
    }

    [Fact]
    public void Different_line_is_measured_between_the_lines()
    {
        var hint = Assert.Single(Hints([Row(1, 100, 0.12)], b: Lap(sideways: 3)));

        Assert.Equal(CoachRule.DifferentLine, hint.Rule);
        Assert.Equal(3, hint.Amount, 1);
    }

    [Fact]
    public void Corner_without_a_cause_is_not_a_different_line_of_zero_metres()
        => Assert.Empty(Hints([Row(1, 100, 0.12)]));   // same line, no braking / apex / throttle difference

    [Fact]
    public void Optimal_b_without_pedals_gives_speed_based_hints()
    {
        // B has no pedals (optimal / AI line): the comparison has no brake or throttle distances, the coach does not fail.
        var hints = Hints([Row(1, 100, 0.2, brake: null, throttle: null, apexKmh: -6)], b: Lap(pedals: false));

        Assert.Equal(CoachRule.CarryApexSpeed, Assert.Single(hints).Rule);
    }
}
