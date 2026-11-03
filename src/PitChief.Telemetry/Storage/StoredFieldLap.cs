using PitChief.Core.Race;
using PitChief.Telemetry.Field;

namespace PitChief.Telemetry.Storage;

/// <summary>A stored rival lap (without its path, see <see cref="ITelemetryStore.GetFieldPathAsync"/>).</summary>
public sealed record StoredFieldLap(
    long Id,
    long DriverId,
    int Number,
    double? LapTimeSeconds,
    SectorTimes Sectors,
    bool? Valid,
    FieldLapFlags Flags,
    DateTimeOffset RecordedAt);
