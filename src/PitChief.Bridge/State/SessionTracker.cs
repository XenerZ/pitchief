using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;

namespace PitChief.Bridge.State;

/// <summary>
/// Groups SimHub snapshots into sessions: the identity (driver, game, track, car, session type) plus a start time.
/// A new session starts when the identity or SimHub's session id changes, when the game raises its restart flag
/// (once per raise), or when the lap time on lap 0/1 goes back by more than a second. Not thread-safe: one consumer.
/// </summary>
public sealed class SessionTracker(IClock clock)
{
    private SessionKey? _key;
    private string? _sourceId;
    private bool _restartRaised;
    private int? _lap;
    private double? _lapTime;
    private double? _lapDistance;

    public SessionKey Track(SimSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var s = snapshot.Session;
        var p = snapshot.Player;
        var identity = new SessionKey(p?.Name ?? "", 0, s.Game, s.TrackId, p?.CarModel ?? "", s.SessionTypeName);

        var restartRaised = s.Restarted && !_restartRaised;
        // SimHub resets the clock and the distance one packet before CurrentLap at the line (step 0, AC and LMU): that is
        // a lap ending, not a restart.
        var atTheLine = s.TrackLength is { } length && _lapDistance > 0.9 * length && p?.LapDistance < 0.1 * length;
        var lapTimeWentBack = p?.CurrentLap is 0 or 1 && p.CurrentLap == _lap && p.CurrentLapTime < _lapTime - 1 && !atTheLine;
        var otherSourceSession = s.SourceSessionId is not null && _sourceId is not null && s.SourceSessionId != _sourceId;

        if (_key is null || _key with { SessionStartUnix = 0 } != identity || restartRaised || lapTimeWentBack || otherSourceSession)
        {
            var start = clock.UtcNow.ToUnixTimeSeconds();
            if (_key is { } previous && start <= previous.SessionStartUnix) start = previous.SessionStartUnix + 1;
            _key = identity with { SessionStartUnix = start };
        }

        _restartRaised = s.Restarted;
        _sourceId = s.SourceSessionId ?? _sourceId;
        _lap = p?.CurrentLap;
        _lapTime = p?.CurrentLapTime;
        _lapDistance = p?.LapDistance;
        return _key;
    }

    public void Reset()
    {
        _key = null;
        _sourceId = null;
        _restartRaised = false;
        _lap = null;
        _lapTime = null;
        _lapDistance = null;
    }
}
