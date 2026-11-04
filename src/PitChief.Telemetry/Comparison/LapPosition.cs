using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Comparison;

/// <summary>Where a lap is at a moment of its lap time (the map's player and ghost dots).</summary>
public readonly record struct LapPositionAt(double Distance, double X, double Z);

/// <summary>
/// A lap's position at a time and its time at a distance, linear between the nearest grid points that have a time;
/// a time before the first or after the last such point stays at that point.
/// </summary>
public static class LapPosition
{
    public static LapPositionAt? AtTime(IReadOnlyList<LapPoint> lap, double seconds)
    {
        LapPoint? before = null;
        foreach (var p in lap)
        {
            if (!float.IsFinite(p.Time)) continue;
            if (p.Time >= seconds)
            {
                if (before is not { } b || p.Time <= b.Time) return At(p);
                var f = (seconds - b.Time) / (p.Time - b.Time);
                return new LapPositionAt(Lerp(b.Distance, p.Distance, f), Lerp(b.X, p.X, f), Lerp(b.Z, p.Z, f));
            }
            before = p;
        }
        return before is { } last ? At(last) : null;
    }

    /// <summary>The lap's time at a distance; 0 before its first timed point, its last point's time after the end.</summary>
    public static double TimeAt(IReadOnlyList<LapPoint> lap, double distance)
    {
        LapPoint? before = null;
        foreach (var p in lap)
        {
            if (!float.IsFinite(p.Time)) continue;
            if (p.Distance >= distance)
            {
                if (before is not { } b) return distance < p.Distance ? 0 : p.Time;
                if (p.Distance <= b.Distance) return p.Time;
                return b.Time + (p.Time - b.Time) * (distance - b.Distance) / (p.Distance - b.Distance);
            }
            before = p;
        }
        return before?.Time ?? 0;
    }

    private static LapPositionAt At(LapPoint p) => new(p.Distance, p.X, p.Z);

    private static double Lerp(double a, double b, double f) => a + (b - a) * f;
}
