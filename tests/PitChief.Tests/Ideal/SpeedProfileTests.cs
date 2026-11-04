using PitChief.Telemetry.Ideal;

namespace PitChief.Tests.Ideal;

public sealed class SpeedProfileTests
{
    private const double G = 9.81;

    /// <summary>The same limits at every speed (lateral 1.2 g, braking 1.0 g, acceleration 0.4 g), top speed 250 km/h.</summary>
    private static CarPerformance Car(double topKmh = 250)
        => new([.. Enumerable.Range(0, 14).Select(k => new PerformanceBin(k * 20, 1.2, 1.0, 0.4))], topKmh, PerformanceSource.Measured, 3);

    /// <summary>A path from pieces (length m, curvature 1/m), a point every 5 m; positions unused by the speed profile.</summary>
    private static IdealPath Path(params (double Length, double Curvature)[] pieces)
    {
        var k = new List<double>();
        foreach (var (length, curvature) in pieces)
            for (var s = 0.0; s < length; s += 5) k.Add(curvature);
        var n = k.Count;
        var arc = Enumerable.Range(0, n).Select(i => i * 5.0).ToList();
        return new IdealPath([.. Enumerable.Range(0, n).Select(i => (i * 5.0, 0.0))], k, arc, arc, n * 5.0);
    }

    [Fact]
    public void On_a_circle_the_speed_is_the_grip_limit()
    {
        var r = 300.0;
        var trace = SpeedProfile.Compute(Path((2 * Math.PI * r, 1 / r)), Car());

        var v = Math.Sqrt(1.2 * G * r);
        Assert.All(trace.Speed, s => Assert.Equal(v, s, v * 0.01));
        Assert.Equal(2 * Math.PI * r / v, trace.LapTime, 0.5);
    }

    [Fact]
    public void Braking_ends_before_the_hairpin_apex_and_throttle_follows_it()
    {
        // 500 m straight, 180° hairpin of 30 m (94 m), 500 m straight, the same hairpin back.
        var hairpin = Math.PI * 30;
        var trace = SpeedProfile.Compute(Path((500, 0), (hairpin, 1 / 30.0), (500, 0), (hairpin, 1 / 30.0)), Car());

        var apex = (int)((500 + hairpin / 2) / 5);
        Assert.Equal(Math.Sqrt(1.2 * G * 30), trace.Speed[apex], 0.5);
        Assert.True(trace.LongitudinalAcceleration[(int)(460 / 5)] < -5, "braking 40 m before the hairpin");
        Assert.True(trace.LongitudinalAcceleration[(int)((500 + hairpin + 40) / 5)] > 1, "accelerating 40 m after it");
    }

    [Fact]
    public void Braking_in_a_corner_is_weaker_than_on_a_straight()
    {
        // A long sweeper (R 200) right after a straight: braking reaches its full 1 g only while straight.
        var trace = SpeedProfile.Compute(Path((800, 0), (300, 1 / 200.0), (400, 1 / 40.0), (800, 0)), Car());
        var path = Path((800, 0), (300, 1 / 200.0), (400, 1 / 40.0), (800, 0));

        var straight = trace.LongitudinalAcceleration.Where((a, i) => path.Curvature[i] == 0).Min();
        var cornering = Enumerable.Range(0, path.Points.Count)
            .Where(i => path.Curvature[i] > 0 && trace.Speed[i] * trace.Speed[i] * path.Curvature[i] > 0.8 * 1.2 * G)
            .Select(i => trace.LongitudinalAcceleration[i]).Min();
        Assert.True(straight < -0.95 * G, $"straight {straight:0.0}");
        Assert.True(cornering > 0.75 * straight, $"cornering {cornering:0.0} vs straight {straight:0.0}");
    }

    [Fact]
    public void Speed_never_exceeds_the_top_speed()
    {
        var trace = SpeedProfile.Compute(Path((3000, 0), (Math.PI * 50, 1 / 50.0), (3000, 0), (Math.PI * 50, 1 / 50.0)), Car(180));

        Assert.All(trace.Speed, v => Assert.True(v <= 180 / 3.6 + 1e-6));
        Assert.Equal(180 / 3.6, trace.Speed.Max(), 0.01);
    }

    [Fact]
    public void Time_runs_on_along_the_lap()
    {
        var trace = SpeedProfile.Compute(Path((500, 0), (Math.PI * 30, 1 / 30.0), (500, 0), (Math.PI * 30, 1 / 30.0)), Car());

        Assert.Equal(0, trace.Time[0]);
        for (var i = 1; i < trace.Time.Count; i++) Assert.True(trace.Time[i] > trace.Time[i - 1]);
        Assert.True(trace.LapTime > trace.Time[^1]);
    }
}
