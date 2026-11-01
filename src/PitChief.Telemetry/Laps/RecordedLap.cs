using PitChief.Bridge.Telemetry;

namespace PitChief.Telemetry.Laps;

/// <summary>A finished lap resampled to <see cref="PointCount"/> points evenly spaced by distance.</summary>
/// <param name="Coverage">Share of distance bins (0..1) that held a real sample.</param>
public sealed record RecordedLap(
    SessionKey Session,
    int Number,
    double LapTimeSeconds,
    bool Valid,
    bool Pit,
    double Coverage,
    double TrackLength,
    IReadOnlyList<LapPoint> Points)
{
    public const int PointCount = 500;
}
