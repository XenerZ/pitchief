namespace PitChief.Core.Race;

/// <summary>Everything one update of the data source says about the session, the player and the field.</summary>
/// <param name="ReceivedAt">When PitChief received it.</param>
/// <param name="PacketTime">The source's own timestamp of the data (identifies repeats).</param>
/// <param name="FieldKnown">
/// False when this update carries no field (its fetch failed or had none): <paramref name="Drivers"/> is then empty but
/// does not mean everyone left.
/// </param>
public sealed record SimSnapshot(
    DateTimeOffset ReceivedAt,
    DateTimeOffset? PacketTime,
    SessionInfo Session,
    PlayerTelemetry? Player,
    IReadOnlyList<DriverState> Drivers,
    bool FieldKnown = true);
