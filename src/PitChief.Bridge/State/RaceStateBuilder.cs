using PitChief.Bridge.Spotter;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;

namespace PitChief.Bridge.State;

/// <summary>
/// Folds SimHub snapshots and CrewChief shared-memory snapshots into the single <see cref="RaceState"/>.
/// </summary>
/// <remarks>
/// Not thread-safe by design: the bridge's consumer serialises all input on one loop. <see cref="Current"/> is
/// re-evaluated against the clock on every read, so <see cref="RaceState.InSession"/> turns false once the data is
/// older than <see cref="InSessionWindow"/> even when nothing arrives. A new session (different
/// <see cref="SessionKey.SessionStartUnix"/>, from <see cref="SessionTracker"/>) resets the fuel strategy.
/// </remarks>
public sealed class RaceStateBuilder(IClock clock, FuelStrategy fuel, SessionTracker? sessions = null)
{
    private readonly SessionTracker _sessions = sessions ?? new SessionTracker(clock);

    /// <summary>Maximum age of the last telemetry for <see cref="RaceState.InSession"/> to be true.</summary>
    public static readonly TimeSpan InSessionWindow = TimeSpan.FromSeconds(2);

    private RaceState _state = RaceState.Empty;

    /// <summary>The state as of now (InSession evaluated at read time).</summary>
    public RaceState Current => WithClock(_state);

    /// <summary>Back to <see cref="RaceState.Empty"/> with a fresh fuel strategy (e.g. before a replay).</summary>
    public RaceState Reset()
    {
        fuel.Reset();
        _sessions.Reset();
        _state = RaceState.Empty;
        return Current;
    }

    /// <summary>A SimHub snapshot: session identity, player, field and fuel (a new session resets the fuel strategy).</summary>
    public RaceState Apply(SimSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var session = _sessions.Track(snapshot);
        if (_state.Session is null || _state.Session.SessionStartUnix != session.SessionStartUnix)
            fuel.Reset();

        var estimate = FuelEstimate.None;
        if (snapshot.Player is { } player)
        {
            fuel.OnFrame(player);
            estimate = fuel.Estimate(player, snapshot.Session);
        }

        _state = _state with
        {
            Session = session,
            Info = snapshot.Session,
            Player = snapshot.Player,
            Drivers = snapshot.FieldKnown ? snapshot.Drivers : _state.Drivers,
            Snapshot = snapshot,
            Fuel = estimate,
            LastTelemetryAt = clock.UtcNow,
        };
        return Current;
    }

    public RaceState Apply(CrewChiefSharedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _state = _state with { CrewChief = snapshot };
        return Current;
    }

    private RaceState WithClock(RaceState state)
    {
        var inSession = state.LastTelemetryAt is { } at && clock.UtcNow - at <= InSessionWindow;
        return inSession == state.InSession ? state : state with { InSession = inSession };
    }
}
