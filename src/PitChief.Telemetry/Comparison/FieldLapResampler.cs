using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Comparison;

/// <summary>A rival's raw path onto the distance grid of the player's laps (spec §2.1).</summary>
public static class FieldLapResampler
{
    /// <summary>A gap between samples longer than this share of the track is not interpolated over (NaN).</summary>
    public const double MaxGapShare = 0.03;

    /// <summary>
    /// <see cref="RecordedLap.PointCount"/> points at <c>i × trackLength / PointCount</c> (the player's grid): time, speed (km/h), X and Z
    /// linear in distance between the samples either side. The line is at 0 m / 0 s and at the track length / the lap time;
    /// samples without distance or time, and samples going backwards, are skipped.
    /// </summary>
    public static IReadOnlyList<LapPoint> Resample(IReadOnlyList<FieldSample> path, double lapTimeSeconds, double trackLength)
    {
        var kept = new List<FieldSample>(path.Count + 2);
        foreach (var s in path)
        {
            if (!float.IsFinite(s.Distance) || !float.IsFinite(s.Time) || s.Distance < 0 || s.Distance > trackLength) continue;
            if (kept.Count > 0 && s.Distance <= kept[^1].Distance) continue;
            kept.Add(s);
        }

        var points = new LapPoint[RecordedLap.PointCount];
        if (kept.Count == 0)
        {
            for (var i = 0; i < points.Length; i++) points[i] = Missing(Grid(i, trackLength));
            return points;
        }

        // The line at both ends: position and speed of the nearest sample.
        if (kept[0].Distance > 0) kept.Insert(0, kept[0] with { Distance = 0, Time = 0 });
        if (kept[^1].Distance < trackLength) kept.Add(kept[^1] with { Distance = (float)trackLength, Time = (float)lapTimeSeconds });

        var maxGap = MaxGapShare * trackLength;
        var k = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var d = Grid(i, trackLength);
            while (k < kept.Count - 2 && kept[k + 1].Distance < d) k++;
            var (a, b) = (kept[k], kept[k + 1]);
            if (b.Distance - a.Distance > maxGap || d < a.Distance || d > b.Distance)
            {
                points[i] = Missing(d);
                continue;
            }

            var f = (d - a.Distance) / (b.Distance - a.Distance);
            float Lerp(float x, float y) => (float)(x + (y - x) * f);
            points[i] = new LapPoint((float)d, Lerp(a.Time, b.Time), Lerp(a.SpeedMs, b.SpeedMs) * 3.6f,
                float.NaN, float.NaN, float.NaN, float.NaN, Lerp(a.X, b.X), Lerp(a.Z, b.Z));
        }

        // Where the samples give no speed, it comes from the lap's own clock over ±SpeedHalfWindow points.
        var timed = points.ToArray();
        for (var i = 0; i < points.Length; i++)
        {
            var (p0, p1) = (timed[Math.Max(0, i - SpeedHalfWindow)], timed[Math.Min(points.Length - 1, i + SpeedHalfWindow)]);
            var dt = p1.Time - p0.Time;
            if (!float.IsFinite(points[i].SpeedKmh) && float.IsFinite(dt) && dt > 0 && float.IsFinite(points[i].Time))
                points[i] = points[i] with { SpeedKmh = (p1.Distance - p0.Distance) / dt * 3.6f };
        }
        return points;
    }

    /// <summary>Grid points either side the speed is measured over (±24 m on a 3 km track).</summary>
    public const int SpeedHalfWindow = 4;

    /// <summary>The player's grid (<see cref="LapResampler"/>): the last point is one step short of the line.</summary>
    private static double Grid(int i, double trackLength) => i * trackLength / RecordedLap.PointCount;

    private static LapPoint Missing(double distance)
        => new((float)distance, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
}
