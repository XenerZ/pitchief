namespace PitChief.Core;

/// <summary>CrewChief's heartbeat as seen by PitChief (e.g. the telemetry <c>tickCount</c>).</summary>
public interface IHeartbeatSource
{
    /// <summary>Latest heartbeat counter; null when unavailable.</summary>
    long? TickCount { get; }

    /// <summary>True when the counter is expected to advance (a game is running).</summary>
    bool TickExpected { get; }
}
