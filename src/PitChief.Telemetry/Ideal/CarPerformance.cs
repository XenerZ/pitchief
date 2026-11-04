using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Ideal;

/// <summary>Where a car's limits come from: the driver's laps, or general values while there are too few.</summary>
public enum PerformanceSource
{
    Measured,
    Estimated,
}

/// <summary>The car's limits from <see cref="FromKmh"/> up to the next bin, in g.</summary>
public sealed record PerformanceBin(double FromKmh, double LateralG, double BrakingG, double AccelerationG);

/// <summary>
/// What the car has shown it can do (spec S3c §2.3): grip in corners, braking and acceleration by speed. A named type of
/// its own: the ideal line uses it now, a future car-setup module will compare it between setups.
/// </summary>
public sealed record CarPerformance(IReadOnlyList<PerformanceBin> Bins, double TopSpeedKmh, PerformanceSource Source, int Laps)
{
    public const double G = 9.81;
    public const double EstimatedLateralG = 1.2;
    public const double EstimatedBrakingG = 1.0;
    public const double EstimatedAccelerationG = 0.4;
    public const double EstimatedTopSpeedKmh = 250;

    /// <summary>General values for a car with too few laps: acceleration falls to 0 at the top speed.</summary>
    public static CarPerformance Estimated { get; } = EstimatedUpTo(EstimatedTopSpeedKmh, 0);

    internal static CarPerformance EstimatedUpTo(double topSpeedKmh, int laps)
    {
        var bins = new List<PerformanceBin>();
        for (var kmh = 0.0; kmh <= topSpeedKmh; kmh += CarPerformanceBuilder.BinKmh)
            bins.Add(new PerformanceBin(kmh, EstimatedLateralG, EstimatedBrakingG, EstimatedAccelerationG * Math.Max(0, 1 - kmh / topSpeedKmh)));
        return new CarPerformance(bins, topSpeedKmh, PerformanceSource.Estimated, laps);
    }

    /// <summary>Grip in a corner at this speed, m/s².</summary>
    public double Lateral(double speedMs) => At(speedMs, b => b.LateralG) * G;

    /// <summary>Braking at this speed, m/s² (positive).</summary>
    public double Braking(double speedMs) => At(speedMs, b => b.BrakingG) * G;

    /// <summary>Acceleration at this speed, m/s²; 0 from the top speed on.</summary>
    public double Acceleration(double speedMs) => speedMs * 3.6 >= TopSpeedKmh ? 0 : At(speedMs, b => b.AccelerationG) * G;

    /// <summary>Linear between the bins' middles; outside them the end bin.</summary>
    private double At(double speedMs, Func<PerformanceBin, double> value)
    {
        if (Bins.Count == 0) return 0;
        var kmh = speedMs * 3.6;
        var half = CarPerformanceBuilder.BinKmh / 2;
        if (kmh <= Bins[0].FromKmh + half) return value(Bins[0]);
        for (var i = 1; i < Bins.Count; i++)
        {
            var mid = Bins[i].FromKmh + half;
            if (kmh > mid) continue;
            var prev = Bins[i - 1].FromKmh + half;
            var f = (kmh - prev) / (mid - prev);
            return value(Bins[i - 1]) + (value(Bins[i]) - value(Bins[i - 1])) * f;
        }
        return value(Bins[^1]);
    }
}

/// <summary>
/// The car's limits from the driver's laps (on the grid): longitudinal a = Δv/Δt and lateral a = v²·κ (κ from the
/// driven line), each over ±2 points, sorted into <see cref="BinKmh"/> speed bins; each limit is the
/// <see cref="Percentile"/>th percentile (capped at <see cref="MaxG"/> against noise). Bins without data take their
/// neighbours; with fewer than <see cref="MinLaps"/> laps the result is <see cref="CarPerformance.Estimated"/>.
/// </summary>
public static class CarPerformanceBuilder
{
    public const int MinLaps = 3;
    public const double BinKmh = 20;
    public const double Percentile = 98;
    public const double TopSpeedPercentile = 99;
    public const double MaxG = 3;
    private const double CorneringMs2 = 0.5;

    /// <summary>Lateral samples count as cornering from this share of the car's overall lateral limit (a bend on a straight does not).</summary>
    public const double CorneringShare = 0.5;

    /// <summary>A bin with fewer samples is treated as empty (takes its neighbours).</summary>
    public const int MinSamples = 10;
    private const double LongitudinalMs2 = 0.2;
    private const int Span = 2;

    public static CarPerformance Build(IReadOnlyList<IReadOnlyList<LapPoint>> laps)
    {
        var used = laps.Where(l => l.Count > 2 * Span + 1).ToList();
        var speeds = used.SelectMany(l => l).Where(p => float.IsFinite(p.SpeedKmh)).Select(p => (double)p.SpeedKmh).ToList();
        var top = speeds.Count > 0 ? Pct(speeds, TopSpeedPercentile) : CarPerformance.EstimatedTopSpeedKmh;
        if (used.Count < MinLaps || top <= 0) return CarPerformance.EstimatedUpTo(speeds.Count > 0 ? top : CarPerformance.EstimatedTopSpeedKmh, used.Count);

        var bins = (int)(top / BinKmh) + 1;
        var lat = Lists(bins);
        var brake = Lists(bins);
        var accel = Lists(bins);
        var lapsWithSamples = 0;
        foreach (var lap in used)
        {
            var gave = false;
            for (var i = Span; i < lap.Count - Span; i++)
            {
                var (a, p, b) = (lap[i - Span], lap[i], lap[i + Span]);
                if (!Timed(a) || !Timed(p) || !Timed(b) || b.Time <= a.Time) continue;
                gave = true;
                var v = p.SpeedKmh / 3.6;
                var bin = Math.Min((int)(p.SpeedKmh / BinKmh), bins - 1);
                var ax = (b.SpeedKmh - a.SpeedKmh) / 3.6 / (b.Time - a.Time);
                if (ax < -LongitudinalMs2) brake[bin].Add(-ax);
                else if (ax > LongitudinalMs2) accel[bin].Add(ax);
                if (!Placed(a) || !Placed(p) || !Placed(b)) continue;   // lateral needs the driven line
                var ay = v * v * Curvature(a, p, b);
                if (ay > CorneringMs2) lat[bin].Add(ay);
            }
            if (gave) lapsWithSamples++;
        }
        if (lapsWithSamples < MinLaps) return CarPerformance.EstimatedUpTo(top, lapsWithSamples);

        // Only real cornering sets the grip: samples under half of the overall limit (a bend on a straight) are dropped.
        var allLateral = lat.SelectMany(l => l).ToList();
        if (allLateral.Count > 0)
        {
            var floor = CorneringShare * Pct(allLateral, Percentile);
            for (var k = 0; k < bins; k++) lat[k].RemoveAll(v => v < floor);
        }
        var latG = Fill(lat, CarPerformance.EstimatedLateralG);
        var brakeG = Fill(brake, CarPerformance.EstimatedBrakingG);
        var accelG = Fill(accel, CarPerformance.EstimatedAccelerationG);
        var result = Enumerable.Range(0, bins).Select(k => new PerformanceBin(k * BinKmh, latG[k], brakeG[k], accelG[k])).ToList();
        return new CarPerformance(result, top, PerformanceSource.Measured, lapsWithSamples);
    }

    private static List<double>[] Lists(int n) => [.. Enumerable.Range(0, n).Select(_ => new List<double>())];

    private static bool Timed(LapPoint p) => float.IsFinite(p.SpeedKmh) && float.IsFinite(p.Time);

    private static bool Placed(LapPoint p) => float.IsFinite(p.X) && float.IsFinite(p.Z);

    /// <summary>1 / radius of the circle through three points (0 when they are in a line).</summary>
    private static double Curvature(LapPoint a, LapPoint b, LapPoint c)
    {
        var ab = Dist(a, b);
        var bc = Dist(b, c);
        var ca = Dist(c, a);
        var cross = Math.Abs((b.X - a.X) * (double)(c.Z - a.Z) - (b.Z - a.Z) * (double)(c.X - a.X));
        var denominator = ab * bc * ca;
        return denominator < 1e-9 ? 0 : 2 * cross / denominator;
    }

    private static double Dist(LapPoint a, LapPoint b) => Math.Sqrt((a.X - b.X) * (double)(a.X - b.X) + (a.Z - b.Z) * (double)(a.Z - b.Z));

    /// <summary>Each bin's percentile in g (≤ <see cref="MaxG"/>), empty bins linear between their neighbours.</summary>
    private static double[] Fill(List<double>[] samples, double fallbackG)
    {
        var g = samples.Select(s => s.Count < MinSamples ? double.NaN : Math.Min(Pct(s, Percentile) / CarPerformance.G, MaxG)).ToArray();
        var known = Enumerable.Range(0, g.Length).Where(k => double.IsFinite(g[k])).ToList();
        if (known.Count == 0) return [.. g.Select(_ => fallbackG)];
        for (var k = 0; k < g.Length; k++)
        {
            if (double.IsFinite(g[k])) continue;
            var lo = known.LastOrDefault(j => j < k, -1);
            var hi = known.FirstOrDefault(j => j > k, -1);
            g[k] = lo < 0 ? g[hi] : hi < 0 ? g[lo] : g[lo] + (g[hi] - g[lo]) * (k - lo) / (hi - lo);
        }
        return g;
    }

    private static double Pct(List<double> values, double percent)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var rank = percent / 100 * (sorted.Count - 1);
        var lo = (int)Math.Floor(rank);
        var hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }
}
