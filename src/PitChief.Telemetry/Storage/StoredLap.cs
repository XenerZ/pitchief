namespace PitChief.Telemetry.Storage;

/// <param name="Partial">See <see cref="Laps.RecordedLap.Partial"/>: never a best lap or reference.</param>
public sealed record StoredLap(
    long Id,
    long SessionId,
    int Number,
    double LapTimeSeconds,
    bool Valid,
    bool Pit,
    double Coverage,
    DateTimeOffset RecordedAt,
    bool Partial = false);
