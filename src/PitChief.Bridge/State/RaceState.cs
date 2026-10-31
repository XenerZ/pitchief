using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.Telemetry;

namespace PitChief.Bridge.State;

/// <summary>Snapshot of everything the live pitboard shows; immutable, replaced on every update.</summary>
/// <param name="Session">Identity of the current session, null before the first telemetry message.</param>
/// <param name="Frame">Latest telemetry frame.</param>
/// <param name="Fuel">Fuel estimate for <paramref name="Frame"/>.</param>
/// <param name="LastTelemetryAt">When PitChief received the latest telemetry (clock time).</param>
/// <param name="CrewChief">Latest CrewChief shared-memory snapshot.</param>
/// <param name="InSession">Telemetry arrived within the last 2 seconds.</param>
public sealed record RaceState(
    SessionKey? Session,
    TelemetryFrame? Frame,
    FuelEstimate Fuel,
    DateTimeOffset? LastTelemetryAt,
    CrewChiefSharedSnapshot? CrewChief,
    bool InSession)
{
    /// <summary>State before any telemetry or snapshot was seen.</summary>
    public static RaceState Empty { get; } = new(null, null, FuelEstimate.None, null, null, false);
}
