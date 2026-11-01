using PitChief.Bridge.Telemetry;

namespace PitChief.Telemetry.Storage;

/// <summary>Decides whether a lap belongs to the last stored session (ruling R12).</summary>
public static class SessionContinuity
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Same game/track/car and session type, and either the same CrewChief session (the key's SessionStartUnix is the
    /// one the session's latest lap was saved under: always, however long the pause) or <paramref name="now"/> within
    /// <see cref="Window"/> of the session's last lap (a watchdog restart of CrewChief changes SessionStartUnix and the
    /// driver). The "NewSession" marker matches any session type.
    /// </summary>
    public static bool Continues(StoredSession last, SessionKey key, DateTimeOffset now)
        => last.Game == key.Game
           && last.Track == key.Track
           && last.Car == key.Car
           && (key.IsNewSessionMarker || last.SessionType == key.SessionType)
           && ((key.SessionStartUnix > 0 && last.LastStartUnix == key.SessionStartUnix) || now - last.LastLapAt <= Window);

    /// <summary>
    /// The in-memory form of <see cref="Continues(StoredSession, SessionKey, DateTimeOffset)"/>: a lap under
    /// <paramref name="key"/> continues the session whose previous lap was saved under <paramref name="previous"/> at
    /// <paramref name="previousLapAt"/>.
    /// </summary>
    public static bool Continues(SessionKey previous, DateTimeOffset previousLapAt, SessionKey key, DateTimeOffset now)
        => previous.Game == key.Game
           && previous.Track == key.Track
           && previous.Car == key.Car
           && (key.IsNewSessionMarker || previous.IsNewSessionMarker || previous.SessionType == key.SessionType)
           && ((key.SessionStartUnix > 0 && previous.SessionStartUnix == key.SessionStartUnix) || now - previousLapAt <= Window);
}
