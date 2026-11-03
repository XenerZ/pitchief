using PitChief.Bridge.Spotter;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Bridge.State;

/// <summary>Snapshot of everything the live pitboard shows; immutable, replaced on every update.</summary>
/// <param name="Session">Identity of the current session, null before the first SimHub snapshot.</param>
/// <param name="Fuel">Fuel estimate for <see cref="Player"/>.</param>
/// <param name="LastTelemetryAt">When PitChief received the latest SimHub snapshot (clock time).</param>
/// <param name="CrewChief">Latest CrewChief shared-memory snapshot (the spotter).</param>
/// <param name="InSession">A snapshot arrived within the last 2 seconds.</param>
public sealed record RaceState(
    SessionKey? Session,
    FuelEstimate Fuel,
    DateTimeOffset? LastTelemetryAt,
    CrewChiefSharedSnapshot? CrewChief,
    bool InSession)
{
    /// <summary>State before any snapshot was seen.</summary>
    public static RaceState Empty { get; } = new(null, FuelEstimate.None, null, null, false);

    /// <summary>The session as SimHub reports it; null before the first snapshot.</summary>
    public SessionInfo? Info { get; init; }

    /// <summary>The player's car from the latest SimHub snapshot.</summary>
    public PlayerTelemetry? Player { get; init; }

    /// <summary>Every car in the session, the player's included; empty when the source gives no field.</summary>
    public IReadOnlyList<DriverState> Drivers { get; init; } = [];

    /// <summary>
    /// The latest SimHub snapshot as received (its packet time, and whether it carried the field: <see cref="Drivers"/>
    /// keeps the previous field when it did not); null before the first one.
    /// </summary>
    public SimSnapshot? Snapshot { get; init; }
}
