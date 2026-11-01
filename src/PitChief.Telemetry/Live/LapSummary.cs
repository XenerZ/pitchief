using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Storage;

namespace PitChief.Telemetry.Live;

/// <summary>Analysis of a just-finished lap against the reference that was active while it was driven.</summary>
/// <param name="Lap">The stored lap; null during a replay or when it could not be saved.</param>
/// <param name="DiffToReferenceSeconds">Lap time minus reference lap time; null without a reference.</param>
/// <param name="TopLosses">At most 3 corners with the largest time loss (loss &gt; 0), largest first.</param>
/// <param name="Corners">The corner map this summary was computed with; kept even if the map is recomputed later.</param>
public sealed record LapSummary(
    StoredLap? Lap,
    int Number,
    double LapTimeSeconds,
    double? DiffToReferenceSeconds,
    IReadOnlyList<CornerComparison> TopLosses,
    IReadOnlyList<Corner> Corners);
