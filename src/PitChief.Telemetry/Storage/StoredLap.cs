namespace PitChief.Telemetry.Storage;

public sealed record StoredLap(
    long Id,
    long SessionId,
    int Number,
    double LapTimeSeconds,
    bool Valid,
    bool Pit,
    double Coverage,
    DateTimeOffset RecordedAt);
