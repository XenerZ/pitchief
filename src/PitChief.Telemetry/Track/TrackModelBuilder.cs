using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Track;

/// <summary>
/// The track learned from driven laps (spec §4.3), for games whose track files cannot be read (LMU) and AC without a
/// <c>fast_lane.ai</c>: the corridor every car used and the AI line (the median of the rivals' best laps). All laps are
/// on the distance grid (<see cref="RecordedLap.PointCount"/> points), so point i of every lap is at the same distance.
/// </summary>
public static class TrackModelBuilder
{
    public const int MinLapsForEdges = 3;
    public const int MinDriversForAi = 3;
    public const double EdgeMarginMeters = 0.5;
    public const double LowPercentile = 1;
    public const double HighPercentile = 99;

    /// <summary>
    /// The median line and the edges at the 1st and 99th percentile of the sideways offsets (± <see cref="EdgeMarginMeters"/>);
    /// null with fewer than <see cref="MinLapsForEdges"/> laps that have positions. A grid point with fewer such laps gets
    /// NaN edges.
    /// </summary>
    public static TrackGeometry? Corridor(IReadOnlyList<IReadOnlyList<LapPoint>> laps, double trackLength)
    {
        var mapped = laps.Where(l => l.Count > 0 && l.Count(p => float.IsFinite(p.X) && float.IsFinite(p.Z)) >= 2).ToList();
        if (mapped.Count < MinLapsForEdges || trackLength <= 0) return null;
        var n = mapped.Min(l => l.Count);

        var line = new TrackPoint[n];
        for (var i = 0; i < n; i++)
        {
            var at = mapped.Select(l => l[i]).Where(p => float.IsFinite(p.X) && float.IsFinite(p.Z)).ToList();
            var d = (float)(i * trackLength / n);
            line[i] = at.Count >= MinLapsForEdges
                ? new TrackPoint(d, (float)Median(at.Select(p => (double)p.X)), (float)Median(at.Select(p => (double)p.Z)))
                : new TrackPoint(d, float.NaN, float.NaN);
        }

        var left = new EdgePoint[n];
        var right = new EdgePoint[n];
        var none = new EdgePoint(float.NaN, float.NaN);
        for (var i = 0; i < n; i++)
        {
            left[i] = right[i] = none;
            var here = line[i];
            var a = line[(i - 1 + n) % n];
            var b = line[(i + 1) % n];
            if (!float.IsFinite(here.X) || !float.IsFinite(a.X) || !float.IsFinite(b.X)) continue;
            var (tx, tz) = ((double)b.X - a.X, (double)b.Z - a.Z);
            var t = Math.Sqrt(tx * tx + tz * tz);
            if (t < 1e-6) continue;
            var (nx, nz) = (-tz / t, tx / t);

            var offsets = mapped.Select(l => l[i]).Where(p => float.IsFinite(p.X) && float.IsFinite(p.Z))
                .Select(p => (p.X - here.X) * nx + (p.Z - here.Z) * nz).OrderBy(o => o).ToList();
            if (offsets.Count < MinLapsForEdges) continue;
            var low = Percentile(offsets, LowPercentile) - EdgeMarginMeters;
            var high = Percentile(offsets, HighPercentile) + EdgeMarginMeters;
            right[i] = new EdgePoint((float)(here.X + nx * high), (float)(here.Z + nz * high));
            left[i] = new EdgePoint((float)(here.X + nx * low), (float)(here.Z + nz * low));
        }

        return new TrackGeometry(line, left, right, trackLength, TrackGeometrySource.Laps);
    }

    /// <summary>
    /// The AI line as a lap: each driver's fastest lap once, then at every grid point the median position, time and speed;
    /// the lap time is the median of those laps' times. Null with fewer than <see cref="MinDriversForAi"/> drivers.
    /// </summary>
    public static ComparableLap? AiReference(IReadOnlyList<ComparableLap> rivalBests, double trackLength)
    {
        var bests = rivalBests.GroupBy(l => l.DriverName).Select(g => g.MinBy(l => l.LapTimeSeconds)!).ToList();
        if (bests.Count < MinDriversForAi || trackLength <= 0) return null;
        var n = bests.Min(l => l.Points.Count);
        if (n < 2) return null;

        var points = new LapPoint[n];
        var lastTime = 0f;
        for (var i = 0; i < n; i++)
        {
            var at = bests.Select(l => l.Points[i]).ToList();
            var time = MedianOf(at, p => p.Time);
            if (float.IsFinite(time)) lastTime = time = Math.Max(time, lastTime);
            points[i] = new LapPoint((float)(i * trackLength / n), time, MedianOf(at, p => p.SpeedKmh),
                float.NaN, float.NaN, float.NaN, float.NaN, MedianOf(at, p => p.X), MedianOf(at, p => p.Z));
        }

        var lapTime = Median(bests.Select(l => l.LapTimeSeconds));
        return new ComparableLap(ComparableSource.AiLine, 0, 0, "AI", bests[0].Car, null, 0, lapTime, SectorTimes.Empty, true, points);
    }

    private static float MedianOf(IEnumerable<LapPoint> points, Func<LapPoint, float> channel)
    {
        var values = points.Select(channel).Where(float.IsFinite).Select(v => (double)v).ToList();
        return values.Count == 0 ? float.NaN : (float)Median(values);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>Linear between the nearest ranks of an ascending list.</summary>
    private static double Percentile(IReadOnlyList<double> sorted, double percent)
    {
        var rank = percent / 100 * (sorted.Count - 1);
        var lo = (int)Math.Floor(rank);
        var hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }
}
