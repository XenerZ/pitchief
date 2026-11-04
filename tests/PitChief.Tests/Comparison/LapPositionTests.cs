using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Comparison;

public sealed class LapPositionTests
{
    /// <summary>Points every 10 m along X, 0.5 s apart (20 m/s); point 3 has no time.</summary>
    private static List<LapPoint> Lap() => [.. Enumerable.Range(0, 10).Select(i =>
        new LapPoint(i * 10, i == 3 ? float.NaN : i * 0.5f, 72, 1, 0, 3, 0, i * 10, 5))];

    [Fact]
    public void Position_between_points_is_interpolated_by_time()
    {
        var p = LapPosition.AtTime(Lap(), 1.25)!.Value;

        Assert.Equal(25, p.Distance, 3);
        Assert.Equal(25, p.X, 3);
        Assert.Equal(5, p.Z, 3);
    }

    [Fact]
    public void A_point_without_time_is_skipped()
    {
        var p = LapPosition.AtTime(Lap(), 1.75)!.Value;   // between point 2 (1.0 s) and point 4 (2.0 s)

        Assert.Equal(35, p.Distance, 3);
    }

    [Fact]
    public void Times_outside_the_lap_stay_at_its_ends()
    {
        Assert.Equal(0, LapPosition.AtTime(Lap(), -3)!.Value.Distance, 3);
        Assert.Equal(90, LapPosition.AtTime(Lap(), 99)!.Value.Distance, 3);
        Assert.Null(LapPosition.AtTime([], 1));
    }

    [Fact]
    public void Time_at_a_distance_is_interpolated()
    {
        Assert.Equal(1.25, LapPosition.TimeAt(Lap(), 25), 3);
        Assert.Equal(0, LapPosition.TimeAt(Lap(), -5), 3);
    }
}
