namespace PitChief.Telemetry.Storage;

public sealed record StoredSession(
    long Id,
    string Game,
    string Track,
    string Car,
    string SessionType,
    string Driver,
    DateTimeOffset StartedAt,
    DateTimeOffset LastLapAt,
    int LapCount,
    double? BestLapSeconds);
