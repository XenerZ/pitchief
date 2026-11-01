using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Live;

/// <summary>The lap the live delta currently compares against (R8).</summary>
/// <param name="LapId">Stored lap id; null for a lap kept only in memory (replay, unavailable database).</param>
/// <param name="LapTimeSeconds">Its lap time.</param>
/// <param name="Valid">False for an invalid lap used because no valid one exists (R4).</param>
/// <param name="Points">Its 500 resampled points (positions for the track map).</param>
public sealed record ReferenceLapInfo(long? LapId, double LapTimeSeconds, bool Valid, IReadOnlyList<LapPoint> Points);
