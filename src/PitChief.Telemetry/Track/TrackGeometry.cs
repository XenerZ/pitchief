namespace PitChief.Telemetry.Track;

/// <summary>A point of a track's line: distance from the start line and world position (X across, Z down the map).</summary>
public readonly record struct TrackPoint(float Distance, float X, float Z);

/// <summary>A point of a track edge (world X/Z); NaN where the edge is not known.</summary>
public readonly record struct EdgePoint(float X, float Z);

/// <summary>Where a track's geometry came from.</summary>
public enum TrackGeometrySource
{
    /// <summary>The game's own track file (AC <c>fast_lane.ai</c>).</summary>
    GameFile,

    /// <summary>Learned from the driven laps (the corridor every car used).</summary>
    Laps,
}

/// <summary>
/// A track's line and its two edges, point for point (<see cref="Line"/>, <see cref="Left"/> and <see cref="Right"/> have
/// the same length). <see cref="Right"/> lies on the side of the normal (-tz, tx) of the direction of travel t.
/// </summary>
public sealed record TrackGeometry(
    IReadOnlyList<TrackPoint> Line,
    IReadOnlyList<EdgePoint> Left,
    IReadOnlyList<EdgePoint> Right,
    double Length,
    TrackGeometrySource Source);
