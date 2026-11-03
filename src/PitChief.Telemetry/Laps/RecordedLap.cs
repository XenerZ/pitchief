using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Telemetry.Laps;

/// <summary>A finished lap resampled to <see cref="PointCount"/> points evenly spaced by distance.</summary>
/// <param name="Coverage">Share of distance bins (0..1) that held a real sample.</param>
/// <param name="Pit">Some sample of the lap was in the pit lane.</param>
/// <param name="Partial">
/// The first lap seen after the recorder (re)started (start, key change, jump): its start was not recorded, so it is
/// never valid and never a best lap or reference. Not a pit lap unless the pit-lane data says so.
/// </param>
public sealed record RecordedLap(
    SessionKey Session,
    int Number,
    double LapTimeSeconds,
    bool Valid,
    bool Pit,
    double Coverage,
    double TrackLength,
    IReadOnlyList<LapPoint> Points,
    bool Partial = false)
{
    public const int PointCount = 500;

    /// <summary>The game's sector times of this lap; empty when it gave none that add up to the lap time.</summary>
    public SectorTimes Sectors { get; init; } = SectorTimes.Empty;
}
