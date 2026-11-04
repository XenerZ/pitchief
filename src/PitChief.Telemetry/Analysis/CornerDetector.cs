using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Analysis;

/// <summary>
/// The lap's corners, numbered from the line. The speed finds the corners a driver brakes for (a minimum the speed
/// recovers from by <see cref="MinSpeedDropKmh"/> on both sides); the track's shape (X/Z of a closed lap) adds the rest,
/// as go-fast and Track Titan number them: in a stretch turning one way by at least <see cref="MinTurnDegrees"/>, a long
/// corner whose speed recovers slowly gets its slowest point, and one taken flat out gets its tightest point.
/// </summary>
public static class CornerDetector
{
    /// <summary>Stored corner maps carry it; a map from another version is recomputed (2: corners from the track's shape).</summary>
    public const int Version = 2;

    public const float MinSpeedDropKmh = 20f;
    public const int Window = 30;

    /// <summary>Inside a turning stretch, the recovery on the slower side may be this small (a long corner's exit).</summary>
    public const float MinExitRecoveryKmh = 5f;

    /// <summary>Half-width of the neighbourhood in which an apex must be the lowest speed.</summary>
    public const int LocalRadius = 5;
    public const float BrakeThreshold = 0.10f;
    public const float ThrottleThreshold = 0.80f;

    /// <summary>Upper bound for the search of braking start / throttle pick-up.</summary>
    public const int MaxSearch = 60;

    /// <summary>Turning rate (° per metre, smoothed) from which a point is in a corner: a radius under ~570 m.</summary>
    public const double MinCurvature = 0.1;

    /// <summary>Total change of direction for a stretch of turning to count as a corner.</summary>
    public const double MinTurnDegrees = 20;

    /// <summary>Points of straighter track (or a turn the other way) a corner may contain before it ends.</summary>
    public const int MaxStraightGap = 3;

    /// <summary>Points around a turning stretch in which a speed minimum still belongs to it.</summary>
    public const int StretchMargin = 5;

    private readonly record struct Stretch(int From, int To, int Tightest);

    public static IReadOnlyList<Corner> Detect(IReadOnlyList<LapPoint> points)
    {
        var n = points.Count;
        if (n < 2 * Window + 1) return [];

        var stretches = Stretches(points) ?? [];
        var apexes = new List<int>();
        var claimed = new bool[stretches.Count];
        var slowExit = new int?[stretches.Count];
        for (var i = 0; i < n; i++)
        {
            if (Recovery(points, i) is not var (left, right)) continue;
            var inside = stretches.FindIndex(s => Within(i, s.From - StretchMargin, s.To + StretchMargin, n));
            if (Math.Min(left, right) >= MinSpeedDropKmh)
            {
                apexes.Add(i);
                if (inside >= 0) claimed[inside] = true;
            }
            else if (inside >= 0 && Math.Max(left, right) >= MinSpeedDropKmh && Math.Min(left, right) >= MinExitRecoveryKmh
                && (slowExit[inside] is not { } best || points[i].SpeedKmh < points[best].SpeedKmh))
            {
                slowExit[inside] = i;
            }
        }

        var corners = apexes.Select(a => Around(points, a, Window, Window)).ToList();
        for (var s = 0; s < stretches.Count; s++)
        {
            if (claimed[s]) continue;
            var (from, to, tightest) = stretches[s];
            var apex = slowExit[s] ?? tightest;
            corners.Add(Around(points, apex, Math.Max((apex - from + n) % n, 1), Math.Max((to - apex + n) % n, 1)));
        }

        return corners.OrderBy(c => c.ApexIndex).Select((c, i) => c with { Number = i + 1 }).ToList();
    }

    /// <summary>A corner at <paramref name="apex"/>: from the braking start to the throttle pick-up, else the given spans.</summary>
    private static Corner Around(IReadOnlyList<LapPoint> p, int apex, int before, int after)
        => new(0, apex,
            Wrap(apex - (FindBrakeOffset(p, apex) ?? before), p.Count),
            Wrap(apex + (FindThrottleOffset(p, apex) ?? after), p.Count));

    /// <summary>
    /// For a local speed minimum (the first point of a flat one): how much the speed recovers within <see cref="Window"/>
    /// before and after it; null for any other point.
    /// </summary>
    private static (float Left, float Right)? Recovery(IReadOnlyList<LapPoint> points, int i)
    {
        var n = points.Count;
        var s = points[i].SpeedKmh;
        if (float.IsNaN(s)) return null;
        var leftMax = s;
        var rightMax = s;
        for (var k = -Window; k <= Window; k++)
        {
            if (k == 0) continue;
            var v = points[Wrap(i + k, n)].SpeedKmh;
            if (float.IsNaN(v)) continue;
            if (Math.Abs(k) <= LocalRadius && (k < 0 ? v <= s : v < s)) return null;
            if (k < 0) leftMax = Math.Max(leftMax, v);
            else rightMax = Math.Max(rightMax, v);
        }
        return (leftMax - s, rightMax - s);
    }

    /// <summary>
    /// Stretches of the lap turning one way by at least <see cref="MinTurnDegrees"/>; null when the lap has no shape to read
    /// (no coordinates, or not a closed loop).
    /// </summary>
    private static List<Stretch>? Stretches(IReadOnlyList<LapPoint> p)
    {
        var n = p.Count;
        var length = 0.0;
        for (var i = 0; i < n; i++)
        {
            if (!float.IsFinite(p[i].X) || !float.IsFinite(p[i].Z)) return null;
            length += Step(p, i);
        }
        if (length < n) return null; // no real coordinates (all zero) or a lap shorter than a metre per point
        // Only a closed loop has a shape to read: the last point is about one step short of the first.
        if (Step(p, n - 1) > 3 * (length - Step(p, n - 1)) / (n - 1)) return null;

        // Heading at each point (from its neighbours), its change per metre, smoothed over ±2 points.
        var heading = new double[n];
        for (var i = 0; i < n; i++)
        {
            var a = p[Wrap(i - 1, n)];
            var b = p[Wrap(i + 1, n)];
            heading[i] = Math.Atan2(b.Z - a.Z, b.X - a.X) * 180 / Math.PI;
        }
        var turn = new double[n];
        for (var i = 0; i < n; i++) turn[i] = Angle(heading[Wrap(i + 1, n)] - heading[i]);
        var rate = new double[n];
        for (var i = 0; i < n; i++)
        {
            double sum = 0, metres = 0;
            for (var k = -2; k <= 2; k++) { sum += turn[Wrap(i + k, n)]; metres += Step(p, Wrap(i + k, n)); }
            rate[i] = metres > 0 ? sum / metres : 0;
        }

        // Start on a straight so no corner is split by the line; a lap that never straightens has no stretches.
        var start = -1;
        for (var i = 0; i < n && start < 0; i++) if (Math.Abs(rate[i]) < MinCurvature) start = i;
        if (start < 0) return [];

        var stretches = new List<Stretch>();
        var k0 = 0;
        while (k0 < n)
        {
            var first = Wrap(start + k0, n);
            if (Math.Abs(rate[first]) < MinCurvature) { k0++; continue; }
            var sign = Math.Sign(rate[first]);

            var last = k0;
            var gap = 0;
            for (var k = k0 + 1; k < n; k++)
            {
                var j = Wrap(start + k, n);
                if (Math.Abs(rate[j]) >= MinCurvature && Math.Sign(rate[j]) == sign) { last = k; gap = 0; }
                else if (++gap > MaxStraightGap) break;
            }

            var total = 0.0;
            var tightest = first;
            for (var m = k0; m <= last; m++)
            {
                var j = Wrap(start + m, n);
                total += turn[j];
                if (Math.Abs(rate[j]) > Math.Abs(rate[tightest])) tightest = j;
            }
            if (Math.Abs(total) >= MinTurnDegrees) stretches.Add(new Stretch(first, Wrap(start + last, n), tightest));
            k0 = last + 1;
        }
        return stretches;
    }

    /// <summary>Whether <paramref name="i"/> lies on the cyclic range from..to (either may be outside 0..n-1).</summary>
    private static bool Within(int i, int from, int to, int n)
    {
        var span = ((to - from) % n + n) % n;
        return ((i - from) % n + n) % n <= span;
    }

    private static double Step(IReadOnlyList<LapPoint> p, int i)
    {
        var a = p[i];
        var b = p[Wrap(i + 1, p.Count)];
        return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
    }

    private static double Angle(double degrees)
    {
        while (degrees > 180) degrees -= 360;
        while (degrees <= -180) degrees += 360;
        return degrees;
    }

    /// <summary>Points back from the apex to the start of the braking zone; null without braking data.</summary>
    internal static int? FindBrakeOffset(IReadOnlyList<LapPoint> p, int apex)
    {
        var n = p.Count;
        int? hit = null;
        for (var k = 1; k <= Window; k++)
        {
            if (p[Wrap(apex - k, n)].Brake > BrakeThreshold) { hit = k; break; }
        }

        if (hit is null) return null;
        var start = hit.Value;
        while (start < MaxSearch && p[Wrap(apex - start - 1, n)].Brake > BrakeThreshold) start++;
        return start;
    }

    /// <summary>Points forward from the apex to the first full-throttle point; null when not found.</summary>
    internal static int? FindThrottleOffset(IReadOnlyList<LapPoint> p, int apex)
    {
        var n = p.Count;
        for (var k = 1; k <= MaxSearch; k++)
        {
            if (p[Wrap(apex + k, n)].Throttle >= ThrottleThreshold) return k;
        }

        return null;
    }

    internal static int Wrap(int i, int n) => ((i % n) + n) % n;
}
