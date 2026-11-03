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

        return (points, Coverage(ordered, trackLength, binWidth));
    }

    /// <summary>
    /// The share of the lap without holes: gaps between samples (and to the line) longer than 4 typical spacings (at
    /// least 2 bins) count as missing. Independent of the sample rate: 10 Hz on a fast short track spaces samples wider
    /// than a bin and is still a whole lap (SimHub Free, step 0).
    /// </summary>
    private const double MaxGapShare = 0.05;   // a gap over 5% of the lap is a hole however sparse the samples
    private const double MaxTimeGapSeconds = 1.0;
    private const double OutageCoverage = 0.8; // below TelemetryService.AnalysisCoverage (0.85): kept, never analysed

    private static double Coverage(LapSample[] ordered, double trackLength, double binWidth)
    {
        if (ordered.Length < 2) return 0;

        var gaps = new double[ordered.Length + 1];
        gaps[0] = Math.Max(0, ordered[0].Distance);
        for (var i = 1; i < ordered.Length; i++) gaps[i] = ordered[i].Distance - ordered[i - 1].Distance;
        gaps[^1] = Math.Max(0, trackLength - ordered[^1].Distance);

        // Zero gaps (LMU repeats the position every other packet, standing still) say nothing about the spacing.
        var inner = gaps[1..^1].Where(g => g > 0).Order().ToArray();
        var spacing = inner.Length > 0 ? inner[inner.Length / 2] : 0;
        var allowed = Math.Min(Math.Max(4 * spacing, 2 * binWidth), MaxGapShare * trackLength);
        var missing = gaps.Where(g => g > allowed).Sum();
        var coverage = Math.Clamp(1 - missing / trackLength, 0, 1);

        // The lap clock runs on while the source is gone: a jump of over a second is an outage, and the trace across it
        // is a straight line, so the lap is not full whatever distance it spans.
        // In time order: by distance, a spin or a stop also jumps in time without any data missing.
        var byTime = ordered.Select(s => s.LapTime).Order().ToArray();
        var outage = false;
        for (var i = 1; i < byTime.Length && !outage; i++) outage = byTime[i] - byTime[i - 1] > MaxTimeGapSeconds;
        return outage ? Math.Min(coverage, OutageCoverage) : coverage;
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
