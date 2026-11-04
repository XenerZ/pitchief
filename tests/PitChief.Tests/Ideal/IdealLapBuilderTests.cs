using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Ideal;

public sealed class IdealLapBuilderTests
{
    private const double G = 9.81;
    private const int N = RecordedLap.PointCount;

    private static CarPerformance Car()
        => new([.. Enumerable.Range(0, 14).Select(k => new PerformanceBin(k * 20, 1.2, 1.0, 0.4))], 250, PerformanceSource.Measured, 5);

    /// <summary>A stadium path (straights and hairpins) whose reference line is <paramref name="referenceLength"/> m long.</summary>
    private static IdealPath Stadium(double referenceLength)
    {
        var k = new List<double>();
        var hairpin = Math.PI * 30;
        foreach (var (length, curvature) in new[] { (500.0, 0.0), (hairpin, 1 / 30.0), (500.0, 0.0), (hairpin, 1 / 30.0) })
            for (var s = 0.0; s < length; s += 5) k.Add(curvature);
        var n = k.Count;
        var arc = Enumerable.Range(0, n).Select(i => i * 5.0).ToList();
        var refStep = referenceLength / n;
        var reference = Enumerable.Range(0, n).Select(i => i * refStep).ToList();
        return new IdealPath([.. Enumerable.Range(0, n).Select(i => (i * 5.0, 1.0))], k, arc, reference, n * 5.0);
    }

    [Fact]
    public void Ideal_lap_sits_on_the_players_grid()
    {
        // Reference line 2394 m (the game's file), the player's lap 2391 m (SimHub).
        var path = Stadium(2394);
        var speed = SpeedProfile.Compute(path, Car());

        var ideal = IdealLapBuilder.Build(path, speed, Car(), 2391, "Mazda MX5 Cup");

        var lap = ideal.Lap;
        Assert.Equal(ComparableSource.Ideal, lap.Source);
        Assert.Equal(N, lap.Points.Count);
        for (var i = 0; i < N; i++) Assert.Equal(i * 2391.0 / N, lap.Points[i].Distance, 2);
        for (var i = 1; i < N; i++) Assert.True(lap.Points[i].Time > lap.Points[i - 1].Time);
        Assert.True(lap.Points[^1].Time < lap.LapTimeSeconds);
        Assert.Equal(speed.LapTime, lap.LapTimeSeconds, 6);
        Assert.Equal(speed.LapTime, ideal.Summary.LapTime, 6);
        Assert.Equal(PerformanceSource.Measured, ideal.Summary.Performance);
        Assert.Equal(5, ideal.Summary.PerformanceLaps);
    }

    [Fact]
    public void Pedals_follow_the_speed_profile()
    {
        var path = Stadium(path0Length);
        var speed = SpeedProfile.Compute(path, Car());

        var lap = IdealLapBuilder.Build(path, speed, Car(), path0Length, "car").Lap;

        // Before the first hairpin (~460 m) the car brakes at its limit; after it (~640 m) it accelerates.
        var before = lap.Points.MinBy(p => Math.Abs(p.Distance - 460 * path0Length / (path.Points.Count * 5.0)));
        var after = lap.Points.MinBy(p => Math.Abs(p.Distance - 640 * path0Length / (path.Points.Count * 5.0)));
        Assert.Equal(1, before.Brake);
        Assert.Equal(0, before.Throttle);
        Assert.Equal(0, after.Brake);
        Assert.Equal(1, after.Throttle);
        Assert.True(float.IsNaN(after.Gear));
    }

    private const double path0Length = 1188.5;
}
