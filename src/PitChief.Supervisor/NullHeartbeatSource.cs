using PitChief.Core;

namespace PitChief.Supervisor;

/// <summary>Heartbeat used until the telemetry bridge provides one: never available, never expected.</summary>
public sealed class NullHeartbeatSource : IHeartbeatSource
{
    public static NullHeartbeatSource Instance { get; } = new();

    public long? TickCount => null;

    public bool TickExpected => false;
}
