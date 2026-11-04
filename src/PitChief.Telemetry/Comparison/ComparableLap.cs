using PitChief.Core.Race;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Comparison;

/// <summary>Where a lap to compare comes from.</summary>
public enum ComparableSource
{
    PlayerLap,
    FieldLap,

    /// <summary>Stitched from the best mini-sectors of several laps (S3b).</summary>
    Optimal,

    /// <summary>The median of the rivals' best laps (S3b).</summary>
    AiLine,

    /// <summary>The ideal line computed from the track and the car's limits (S3c).</summary>
    Ideal,
}

/// <summary>
/// Any lap in the one shape every comparison uses: <see cref="RecordedLap.PointCount"/> points on the distance grid.
/// A rival's lap has no throttle, brake, gear or steering (NaN).
/// </summary>
/// <param name="SourceId">The lap's id in <c>laps</c> (player) or <c>field_laps</c> (rival).</param>
public sealed record ComparableLap(
    ComparableSource Source,
    long SourceId,
    long SessionId,
    string DriverName,
    string Car,
    string? CarClass,
    int Number,
    double LapTimeSeconds,
    SectorTimes Sectors,
    bool Valid,
    IReadOnlyList<LapPoint> Points)
{
    /// <summary>At least two points have a world position.</summary>
    public bool HasMap => Points.Count(p => float.IsFinite(p.X) && float.IsFinite(p.Z)) >= 2;

    /// <summary>For an optimal lap: where each of its mini-sectors comes from; null otherwise.</summary>
    public IReadOnlyList<OptimalSource>? SectorSources { get; init; }

    /// <summary>Share of the grid points that have a time.</summary>
    public double Coverage => Points.Count == 0 ? 0 : (double)Points.Count(p => float.IsFinite(p.Time)) / Points.Count;
}
