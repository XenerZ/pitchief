namespace PitChief.Core.Race;

/// <summary>Everything one update of the data source says about the session, the player and the field.</summary>
/// <param name="ReceivedAt">When PitChief received it.</param>
/// <param name="PacketTime">The source's own timestamp of the data (identifies repeats).</param>
public sealed record SimSnapshot(
    DateTimeOffset ReceivedAt,
    DateTimeOffset? PacketTime,
    SessionInfo Session,
    PlayerTelemetry? Player,
    IReadOnlyList<DriverState> Drivers);
