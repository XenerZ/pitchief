using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Comparison;

/// <summary>One of the lap's equal slices of distance, A against B.</summary>
/// <param name="DiffSeconds">A minus B: positive = A lost time in this slice.</param>
public sealed record MiniSector(
    int Index,
    double StartMeters,
    double EndMeters,
    double TimeA,
    double TimeB,
    double DiffSeconds,
    double? MinSpeedA,
    double? MinSpeedB);

/// <summary>The lap cut into <see cref="Count"/> equal slices of distance (spec §2.3); the differences add up to the lap's.</summary>
public static class MiniSectors
{
    public const int Count = 20;

    public static IReadOnlyList<MiniSector> Compare(IReadOnlyList<LapPoint> a, double lapTimeA, IReadOnlyList<LapPoint> b, double lapTimeB, double trackLength)
    {
        var list = new List<MiniSector>(Count);
        for (var k = 0; k < Count; k++)
        {
            var start = k * trackLength / Count;
            var end = (k + 1) * trackLength / Count;
            var timeA = TimeAt(a, end, lapTimeA, trackLength) - TimeAt(a, start, lapTimeA, trackLength);
            var timeB = TimeAt(b, end, lapTimeB, trackLength) - TimeAt(b, start, lapTimeB, trackLength);
            list.Add(new MiniSector(k, start, end, timeA, timeB, timeA - timeB, MinSpeed(a, start, end), MinSpeed(b, start, end)));
        }
        return list;
    }

    /// <summary>
    /// The lap's time at a distance, linear between the nearest points that have one; 0 at the start, the lap time at the
    /// line (a player lap's last point is one grid step short of it).
    /// </summary>
    internal static double TimeAt(IReadOnlyList<LapPoint> lap, double distance, double lapTime, double trackLength)
    {
        if (distance <= 0) return 0;
        if (distance >= trackLength) return lapTime;
        LapPoint? before = null;
        foreach (var p in lap)
        {
            if (!float.IsFinite(p.Time)) continue;
            if (p.Distance >= distance)
            {
                if (before is not { } b || p.Distance == b.Distance) return p.Time;
                return b.Time + (p.Time - b.Time) * (distance - b.Distance) / (p.Distance - b.Distance);
            }
            before = p;
        }
        return before is { } last ? last.Time + (lapTime - last.Time) * (distance - last.Distance) / (trackLength - last.Distance) : double.NaN;
    }

    private static double? MinSpeed(IReadOnlyList<LapPoint> lap, double start, double end)
    {
        double? min = null;
        foreach (var p in lap)
            if (p.Distance >= start && p.Distance < end && float.IsFinite(p.SpeedKmh) && (min is null || p.SpeedKmh < min)) min = p.SpeedKmh;
        return min;
    }
}
