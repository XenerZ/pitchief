namespace PitChief.Telemetry.Ideal;

/// <summary>Speed (m/s), time from the start (s) and longitudinal acceleration (m/s²) at each point of an <see cref="IdealPath"/>.</summary>
public sealed record SpeedTrace(
    IReadOnlyList<double> Speed,
    IReadOnlyList<double> Time,
    IReadOnlyList<double> LongitudinalAcceleration,
    double LapTime);

/// <summary>
/// The fastest speed along a line for a car (spec S3c §2.4): in corners √(lateral grip / |κ|), capped at the top
/// speed; then a forward pass limited by acceleration and a backward pass limited by braking, both reduced by the
/// friction ellipse (grip used sideways is not available along the line); two turns of the closed loop each.
/// </summary>
public static class SpeedProfile
{
    private const int GripIterations = 4;

    public static SpeedTrace Compute(IdealPath path, CarPerformance car)
    {
        var n = path.Points.Count;
        if (n < 3) return new SpeedTrace([], [], [], 0);
        var top = car.TopSpeedKmh / 3.6;

        var ds = new double[n];
        for (var i = 0; i < n; i++) ds[i] = (i + 1 < n ? path.ArcLength[i + 1] : path.Length) - path.ArcLength[i];

        // The corner limit (grip depends on speed: a few rounds).
        var limit = new double[n];
        for (var i = 0; i < n; i++)
        {
            var k = Math.Abs(path.Curvature[i]);
            var v = top;
            for (var round = 0; round < GripIterations && k > 1e-9; round++) v = Math.Min(top, Math.Sqrt(car.Lateral(v) / k));
            limit[i] = v;
        }

        var speed = (double[])limit.Clone();
        var start = Array.IndexOf(limit, limit.Min());

        // Forward: what acceleration allows from each point to the next.
        for (var step = 0; step < 2 * n; step++)
        {
            var i = (start + step) % n;
            var j = (i + 1) % n;
            var reach = Math.Sqrt(speed[i] * speed[i] + 2 * car.Acceleration(speed[i]) * Ellipse(car, speed[i], path.Curvature[i]) * ds[i]);
            speed[j] = Math.Min(speed[j], reach);
        }

        // Backward: what braking allows into each point from the previous.
        for (var step = 0; step < 2 * n; step++)
        {
            var j = ((start - step) % n + n) % n;
            var i = (j - 1 + n) % n;
            var reach = Math.Sqrt(speed[j] * speed[j] + 2 * car.Braking(speed[j]) * Ellipse(car, speed[j], path.Curvature[j]) * ds[i]);
            speed[i] = Math.Min(speed[i], reach);
        }

        var time = new double[n];
        var accel = new double[n];
        var t = 0.0;
        for (var i = 0; i < n; i++)
        {
            time[i] = t;
            var next = speed[(i + 1) % n];
            var mean = (speed[i] + next) / 2;
            t += mean > 0 ? ds[i] / mean : 0;
            accel[i] = ds[i] > 0 ? (next * next - speed[i] * speed[i]) / (2 * ds[i]) : 0;
        }
        return new SpeedTrace(speed, time, accel, t);
    }

    /// <summary>Share of the longitudinal grip left while cornering at this speed: √(1 − (a_y / a_y,max)²).</summary>
    private static double Ellipse(CarPerformance car, double speed, double curvature)
    {
        var max = car.Lateral(speed);
        if (max <= 0) return 0;
        var used = speed * speed * Math.Abs(curvature) / max;
        return used >= 1 ? 0 : Math.Sqrt(1 - used * used);
    }
}
