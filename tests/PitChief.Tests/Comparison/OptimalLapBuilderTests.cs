using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Comparison;

public sealed class OptimalLapBuilderTests
{
    private const int N = RecordedLap.PointCount;
    private const double L = 2000;

    /// <summary>A lap on the grid whose mini-sector k takes <paramref name="sectorSeconds"/>[k]; optional hole in one sector.</summary>
    private static ComparableLap Lap(string driver, double[] sectorSeconds, bool valid = true, int holeSector = -1, int number = 1)
    {
        var perSector = N / MiniSectors.Count;
        var points = new LapPoint[N];
        for (var i = 0; i < N; i++)
        {
            var k = i / perSector;
            var t = sectorSeconds.Take(k).Sum() + sectorSeconds[k] * (i % perSector) / perSector;
            var hole = k == holeSector && i % perSector != 0;   // inside the slice: its first point is also the previous slice's end
            points[i] = new LapPoint((float)(i * L / N), hole ? float.NaN : (float)t, 150, float.NaN, float.NaN, float.NaN, float.NaN,
                (float)i, 0);
        }
        return new ComparableLap(ComparableSource.FieldLap, number, 1, driver, "car", null, number, sectorSeconds.Sum(), SectorTimes.Empty, valid, points);
    }

    private static double[] Sectors(Func<int, double> f) => [.. Enumerable.Range(0, MiniSectors.Count).Select(f)];

    [Fact]
    public void Optimal_time_is_the_sum_of_the_best_mini_sectors()
    {
        var a = Lap("Bart", Sectors(k => k % 2 == 0 ? 3.0 : 3.4));
        var b = Lap("Frison", Sectors(k => k % 2 == 0 ? 3.3 : 3.1));

        var optimal = OptimalLapBuilder.Build([a, b], L);

        Assert.NotNull(optimal);
        Assert.Equal(10 * 3.0 + 10 * 3.1, optimal!.Lap.LapTimeSeconds, 3);
        Assert.Equal(ComparableSource.Optimal, optimal.Lap.Source);
        Assert.Equal(MiniSectors.Count, optimal.Sources.Count);
        Assert.Equal("Bart", optimal.Sources[0].DriverName);
        Assert.Equal("Frison", optimal.Sources[1].DriverName);
        Assert.Equal(3.1, optimal.Sources[1].SectorSeconds, 3);
    }

    [Fact]
    public void Optimal_points_are_continuous_in_time()
    {
        var optimal = OptimalLapBuilder.Build([Lap("Bart", Sectors(k => k % 2 == 0 ? 3.0 : 3.4)), Lap("Frison", Sectors(k => k % 2 == 0 ? 3.3 : 3.1))], L)!;

        var points = optimal.Lap.Points;
        Assert.Equal(N, points.Count);
        Assert.Equal(0, points[0].Time, 3);
        for (var i = 1; i < N; i++) Assert.True(points[i].Time >= points[i - 1].Time, $"point {i}");
        Assert.True(points[^1].Time < optimal.Lap.LapTimeSeconds);
    }

    [Fact]
    public void Lap_with_a_hole_is_not_used_where_the_hole_is()
    {
        var fastWithHole = Lap("Frison", Sectors(_ => 3.0), holeSector: 7);
        var slower = Lap("Bart", Sectors(_ => 3.2));

        var optimal = OptimalLapBuilder.Build([fastWithHole, slower], L)!;

        Assert.Equal("Bart", optimal.Sources[7].DriverName);
        Assert.Equal("Frison", optimal.Sources[6].DriverName);
        Assert.Equal(19 * 3.0 + 3.2, optimal.Lap.LapTimeSeconds, 3);
        Assert.All(optimal.Lap.Points, p => Assert.True(float.IsFinite(p.Time)));
    }

    [Fact]
    public void Fewer_than_two_suitable_laps_give_null()
        => Assert.Null(OptimalLapBuilder.Build([Lap("Bart", Sectors(_ => 3.0)), Lap("Frison", Sectors(_ => 2.9), valid: false)], L));
}
