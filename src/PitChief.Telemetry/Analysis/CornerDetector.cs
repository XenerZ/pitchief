using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Analysis;

public static class CornerDetector
{
    public const float MinSpeedDropKmh = 20f;
    public const int Window = 30;

    /// <summary>Half-width of the neighbourhood in which an apex must be the lowest speed.</summary>
    public const int LocalRadius = 5;
    public const float BrakeThreshold = 0.10f;
    public const float ThrottleThreshold = 0.80f;

    /// <summary>Upper bound for the search of braking start / throttle pick-up.</summary>
    public const int MaxSearch = 60;

    public static IReadOnlyList<Corner> Detect(IReadOnlyList<LapPoint> points)
    {
        var n = points.Count;
        if (n < 2 * Window + 1) return [];

        var apexes = new List<int>();
        for (var i = 0; i < n; i++)
        {
            var s = points[i].SpeedKmh;
            if (float.IsNaN(s)) continue;
            var isMin = true;
            var leftMax = s;
            var rightMax = s;
            for (var k = -Window; k <= Window; k++)
            {
                if (k == 0) continue;
                var v = points[Wrap(i + k, n)].SpeedKmh;
                if (float.IsNaN(v)) continue;
                // Local minimum in a small neighbourhood; plateau tie-break: the first point of a flat minimum wins.
                if (Math.Abs(k) <= LocalRadius && (k < 0 ? v <= s : v < s)) { isMin = false; break; }
                if (k < 0) leftMax = Math.Max(leftMax, v);
                else rightMax = Math.Max(rightMax, v);
            }

            // The speed must recover by at least the threshold on both sides within the window,
            // so the two dips of a chicane count separately while noise on a slope does not.
            if (isMin && Math.Min(leftMax, rightMax) - s >= MinSpeedDropKmh) apexes.Add(i);
        }

        var corners = new List<Corner>(apexes.Count);
        for (var c = 0; c < apexes.Count; c++)
        {
            var apex = apexes[c];
            corners.Add(new Corner(
                c + 1,
                apex,
                Wrap(apex - (FindBrakeOffset(points, apex) ?? Window), n),
                Wrap(apex + (FindThrottleOffset(points, apex) ?? Window), n)));
        }

        return corners;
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
