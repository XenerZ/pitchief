using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Comparison;

public sealed class MiniSectorsTests
{
    private const double Length = 3000;

    /// <summary>A lap whose speed at distance d is <paramref name="speed"/>(d) km/h; time integrated along the grid.</summary>
    private static List<LapPoint> Lap(Func<double, double> speed)
    {
        var list = new List<LapPoint>();
        double t = 0;
        for (var i = 0; i < RecordedLap.PointCount; i++)
        {
            var d = i * Length / (RecordedLap.PointCount - 1);
            if (i > 0) t += (Length / (RecordedLap.PointCount - 1)) / (speed(d) / 3.6);
            list.Add(new LapPoint((float)d, (float)t, (float)speed(d), 1, 0, 3, 0, (float)d, 0));
        }
        return list;
    }

    [Fact]
    public void Mini_sector_differences_add_up_to_the_lap_difference()
    {
        var a = Lap(d => d < 1500 ? 170 : 190);
        var b = Lap(d => d < 1500 ? 185 : 175);

        var sectors = MiniSectors.Compare(a, a[^1].Time, b, b[^1].Time, Length);

        Assert.Equal(MiniSectors.Count, sectors.Count);
        Assert.Equal(0, sectors[0].StartMeters);
        Assert.Equal(Length / 20, sectors[0].EndMeters, 6);
        Assert.Equal(Length, sectors[^1].EndMeters, 6);
        Assert.Equal(a[^1].Time - b[^1].Time, sectors.Sum(s => s.DiffSeconds), 3);
        Assert.True(sectors[0].DiffSeconds > 0);    // A slower in the first half
        Assert.True(sectors[^1].DiffSeconds < 0);
        Assert.Equal(170, sectors[0].MinSpeedA!.Value, 1);
        Assert.Equal(175, sectors[^1].MinSpeedB!.Value, 1);
    }

    [Fact]
    public void Mini_sector_with_nan_points_has_no_minimum_speed()
    {
        var a = Lap(_ => 180);
        var b = Lap(_ => 180).Select(p => p.Distance is > 150 and < 300 ? p with { SpeedKmh = float.NaN } : p).ToList();

        var sectors = MiniSectors.Compare(a, a[^1].Time, b, b[^1].Time, Length);

        Assert.Null(sectors[1].MinSpeedB);          // 150-300 m
        Assert.NotNull(sectors[1].MinSpeedA);
        Assert.Equal(0, sectors.Sum(s => s.DiffSeconds), 3);
    }

    [Fact]
    public void Sum_equals_the_lap_time_difference_for_player_shaped_laps()
    {
        // Review: a player lap's last point is at 499/500 of the track, short of the line; the lap time closes the last slice.
        static List<LapPoint> PlayerShaped(double speedKmh) => [.. Enumerable.Range(0, RecordedLap.PointCount).Select(i =>
        {
            var d = i * Length / RecordedLap.PointCount;
            return new LapPoint((float)d, (float)(d / (speedKmh / 3.6)), (float)speedKmh, 1, 0, 3, 0, (float)d, 0);
        })];
        var (a, b) = (PlayerShaped(170), PlayerShaped(180));
        var (timeA, timeB) = (Length / (170 / 3.6), Length / (180 / 3.6));

        var sectors = MiniSectors.Compare(a, timeA, b, timeB, Length);

        Assert.Equal(timeA - timeB, sectors.Sum(s => s.DiffSeconds), 3);
        Assert.Equal(sectors[0].DiffSeconds, sectors[^1].DiffSeconds, 3);
    }
}
