using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Ideal;

public sealed class CarPerformanceTests
{
    private const double G = 9.81;

    /// <summary>A driven piece: a straight at a constant acceleration until a target speed, or an arc at constant speed.</summary>
    private abstract record Piece;
    private sealed record Straight(double Acceleration, double UntilSpeed) : Piece;
    private sealed record Arc(double Radius, double Degrees) : Piece;

    /// <summary>Simulates the pieces every 10 ms from <paramref name="startSpeed"/> and puts them on the 500-point grid.</summary>
    private static List<LapPoint> Drive(double startSpeed, params Piece[] pieces)
    {
        var samples = new List<(double S, double T, double V, double X, double Z)>();
        double s = 0, t = 0, v = startSpeed, x = 0, z = 0, heading = 0;
        const double dt = 0.01;
        samples.Add((s, t, v, x, z));
        foreach (var piece in pieces)
        {
            switch (piece)
            {
                case Straight st:
                    while (st.Acceleration > 0 ? v < st.UntilSpeed : v > st.UntilSpeed)
                    {
                        var ds = v * dt;
                        v += st.Acceleration * dt;
                        Step(ds, 0);
                    }
                    break;
                case Arc arc:
                    var length = arc.Radius * arc.Degrees * Math.PI / 180;
                    for (var done = 0.0; done < length;)
                    {
                        var ds = v * dt;
                        done += ds;
                        Step(ds, ds / arc.Radius);
                    }
                    break;
            }
        }

        void Step(double ds, double turn)
        {
            heading += turn;
            x += ds * Math.Cos(heading);
            z += ds * Math.Sin(heading);
            s += ds;
            t += dt;
            samples.Add((s, t, v, x, z));
        }

        var n = RecordedLap.PointCount;
        var total = samples[^1].S;
        var points = new List<LapPoint>(n);
        var j = 0;
        for (var i = 0; i < n; i++)
        {
            var d = i * total / n;
            while (j < samples.Count - 2 && samples[j + 1].S < d) j++;
            var (a, b) = (samples[j], samples[j + 1]);
            var f = b.S > a.S ? (d - a.S) / (b.S - a.S) : 0;
            double L(double p, double q) => p + (q - p) * f;
            points.Add(new LapPoint((float)d, (float)L(a.T, b.T), (float)(L(a.V, b.V) * 3.6), 1, 0, 3, 0, (float)L(a.X, b.X), (float)L(a.Z, b.Z)));
        }
        return points;
    }

    private static List<LapPoint> TestLap()
        => Drive(15, new Straight(3, 35), new Straight(-8, 25), new Arc(100, 270));

    [Fact]
    public void Lateral_braking_and_acceleration_are_recovered_from_laps()
    {
        var car = CarPerformanceBuilder.Build([TestLap(), TestLap(), TestLap()]);

        Assert.Equal(PerformanceSource.Measured, car.Source);
        Assert.Equal(3, car.Laps);
        Assert.Equal(6.25, car.Lateral(25), 6.25 * 0.05);
        Assert.Equal(8, car.Braking(30), 8 * 0.05);
        Assert.Equal(3, car.Acceleration(25), 3 * 0.05);
    }

    [Fact]
    public void Fewer_than_three_laps_are_estimated()
    {
        var car = CarPerformanceBuilder.Build([TestLap(), TestLap()]);

        Assert.Equal(PerformanceSource.Estimated, car.Source);
        Assert.Equal(1.2 * G, car.Lateral(30), 3);
        Assert.Equal(1.0 * G, car.Braking(30), 3);
    }

    [Fact]
    public void Spikes_in_positions_do_not_give_absurd_grip()
    {
        var laps = Enumerable.Range(0, 3).Select(_ =>
        {
            var lap = TestLap();
            lap[250] = lap[250] with { X = lap[250].X + 20 };
            return (IReadOnlyList<LapPoint>)lap;
        }).ToList();

        var car = CarPerformanceBuilder.Build(laps);

        Assert.All(car.Bins, b => Assert.InRange(b.LateralG, 0, 3));
    }

    [Fact]
    public void Bins_without_data_take_their_neighbours()
    {
        // Corners only at 20 m/s (72 km/h, 4 m/s²) and 45 m/s (162 km/h, 6.75 m/s²): 120 km/h lies in between.
        var slow = Drive(20, new Arc(100, 300));
        var fast = Drive(45, new Arc(300, 300));
        var car = CarPerformanceBuilder.Build([slow, fast, slow, fast]);

        Assert.InRange(car.Lateral(120 / 3.6), 4.2, 6.6);
    }

    [Fact]
    public void Bins_with_only_a_few_samples_take_their_neighbours()
    {
        // Monza junior: at 160–180 km/h there are no corners, only a slight bend on a straight (a few samples at ~0.3 g).
        // Those must not set the car's grip at that speed; the corners at lower speed do.
        var corners = Drive(25, new Arc(60, 300));                                     // 90 km/h, 10.4 m/s²
        var straight = Drive(48, new Straight(0.01, 48.2), new Arc(3000, 0.3), new Straight(0.01, 48.4));   // ~173 km/h, ~0.08 g, few points
        var car = CarPerformanceBuilder.Build([corners, straight, corners, straight]);

        Assert.True(car.Lateral(170 / 3.6) > 0.8 * car.Lateral(25), $"{car.Lateral(170 / 3.6):0.0} vs {car.Lateral(25):0.0}");
    }

    [Fact]
    public void Laps_without_positions_still_give_braking_and_acceleration()
    {
        // Final review: longitudinal samples needed X/Z, so such laps gave all-estimated values labelled "Measured".
        var laps = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<LapPoint>)[.. TestLap().Select(p => p with { X = float.NaN, Z = float.NaN })]).ToList();

        var car = CarPerformanceBuilder.Build(laps);

        Assert.Equal(8, car.Braking(30), 8 * 0.05);
        Assert.Equal(1.2 * G, car.Lateral(25), 3);   // no positions: lateral grip stays the estimate
    }

    [Fact]
    public void Laps_that_give_no_samples_are_estimated()
    {
        var laps = Enumerable.Range(0, 3).Select(_ => (IReadOnlyList<LapPoint>)[.. TestLap().Select(p => p with { Time = float.NaN })]).ToList();

        var car = CarPerformanceBuilder.Build(laps);

        Assert.Equal(PerformanceSource.Estimated, car.Source);
    }
}
