namespace PitChief.Telemetry.Laps;

/// <summary>Resamples raw lap samples to <see cref="RecordedLap.PointCount"/> points evenly spaced by distance.</summary>
public static class LapResampler
{
    /// <summary>
    /// Point <c>i</c> sits at distance <c>i * trackLength / 500</c>. Values are linearly interpolated between the
    /// neighbouring samples (gear: nearest); outside the sampled range the nearest sample is used. A channel missing
    /// on either neighbour is <see cref="float.NaN"/>. Coverage is the share of the 500 distance bins that contain at
    /// least one real sample.
    /// </summary>
    public static (IReadOnlyList<LapPoint> Points, double Coverage) Resample(
        IReadOnlyList<LapSample> samples, double trackLength)
    {
        ArgumentNullException.ThrowIfNull(samples);
        const int n = RecordedLap.PointCount;
        var points = new LapPoint[n];
        var ordered = samples
            .Where(s => double.IsFinite(s.Distance) && double.IsFinite(s.LapTime))
            .OrderBy(s => s.Distance)
            .ToArray();

        if (ordered.Length == 0 || !(trackLength > 0))
        {
            for (var i = 0; i < n; i++) points[i] = Empty((float)(i * trackLength / n));
            return (points, 0);
        }

        var binWidth = trackLength / n;
        var covered = new bool[n];
        foreach (var s in ordered)
        {
            var bin = (int)Math.Floor(s.Distance / binWidth);
            if (bin >= 0 && bin < n) covered[bin] = true;
        }

        var hi = 0;
        for (var i = 0; i < n; i++)
        {
            var d = i * binWidth;
            while (hi < ordered.Length && ordered[hi].Distance < d) hi++;

            LapSample a, b;
            if (hi == 0) a = b = ordered[0];
            else if (hi == ordered.Length) a = b = ordered[^1];
            else { a = ordered[hi - 1]; b = ordered[hi]; }

            var span = b.Distance - a.Distance;
            var t = span > 0 ? (d - a.Distance) / span : 0;

            points[i] = new LapPoint(
                (float)d,
                (float)(a.LapTime + (b.LapTime - a.LapTime) * t),
                Lerp(a.SpeedMs, b.SpeedMs, t, 3.6),
                Lerp(a.Throttle, b.Throttle, t),
                Lerp(a.Brake, b.Brake, t),
                Nearest(a.Gear, b.Gear, t),
                Lerp(a.Steering, b.Steering, t),
                Lerp(a.X, b.X, t),
                Lerp(a.Z, b.Z, t));
        }

        return (points, covered.Count(c => c) / (double)n);
    }

    private static LapPoint Empty(float distance) =>
        new(distance, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);

    private static float Lerp(double? a, double? b, double t, double scale = 1)
    {
        if (a is null || b is null) return float.NaN;
        return (float)((a.Value + (b.Value - a.Value) * t) * scale);
    }

    private static float Nearest(int? a, int? b, double t)
    {
        if (a is null || b is null) return float.NaN;
        return t < 0.5 ? a.Value : b.Value;
    }
}
