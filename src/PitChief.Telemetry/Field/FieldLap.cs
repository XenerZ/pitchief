using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Telemetry.Field;

/// <summary>One point of a rival's path; NaN where the game gave no value (AC sends no opponent speed).</summary>
public sealed record FieldSample(float Distance, float Time, float X, float Z, float SpeedMs);

[Flags]
public enum FieldLapFlags
{
    None = 0,

    /// <summary>Started in the pit lane.</summary>
    OutLap = 1,

    /// <summary>Ended in the pit lane.</summary>
    InLap = 2,

    /// <summary>The start of the lap was not seen (PitChief started or the rival joined mid-lap).</summary>
    Partial = 4,
}

/// <summary>A finished lap of a rival (never the player, whose laps are <see cref="Laps.RecordedLap"/>).</summary>
/// <param name="LapTimeSeconds">Null when neither the game nor the recorder could time it.</param>
/// <param name="Valid">Null when the game does not say.</param>
public sealed record FieldLap(
    SessionKey Session,
    DriverState Driver,
    int Number,
    double? LapTimeSeconds,
    SectorTimes Sectors,
    bool? Valid,
    FieldLapFlags Flags,
    IReadOnlyList<FieldSample> Path);
