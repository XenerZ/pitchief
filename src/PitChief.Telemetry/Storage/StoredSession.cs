namespace PitChief.Telemetry.Storage;

/// <param name="LastStartUnix">SessionStartUnix of the key the latest lap was saved under; null in rows saved before it was kept.</param>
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
    double? BestLapSeconds,
    long? LastStartUnix = null);
