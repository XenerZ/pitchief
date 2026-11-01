using PitChief.Bridge.Telemetry;

namespace PitChief.Telemetry.Storage;

/// <summary>Decides whether a lap under a new <see cref="SessionKey"/> belongs to the last stored session.</summary>
public static class SessionContinuity
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Same game/track/car and session type, and <paramref name="now"/> within <see cref="Window"/> of the session's last lap.
    /// Driver and SessionStartUnix are ignored (a watchdog restart of CrewChief changes them). The "NewSession" marker
    /// matches any session type.
    /// </summary>
    public static bool Continues(StoredSession last, SessionKey key, DateTimeOffset now)
        => last.Game == key.Game
           && last.Track == key.Track
           && last.Car == key.Car
           && (key.IsNewSessionMarker || last.SessionType == key.SessionType)
           && now - last.LastLapAt <= Window;
}
