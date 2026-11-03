using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Telemetry.Field;

/// <summary>How a sector time compares: purple = best of the session (everyone, the player included), green = the driver's own best, yellow = slower.</summary>
public enum SectorShade
{
    None,
    SessionBest,
    PersonalBest,
    Slower,
}

/// <summary>One car in the live standings.</summary>
/// <param name="Interval">Seconds to the car ahead (from the gaps to the leader); null for the leader or when unknown.</param>
/// <param name="PositionsGained">Start position minus position; 0 when either is unknown.</param>
/// <param name="Laps">The rival's laps recorded this session, oldest first, without their paths (those stay in the store).</param>
public sealed record StandingsRow(
    DriverState Driver,
    SectorTimes CurrentSectors,
    SectorTimes LastSectors,
    SectorTimes BestSectors,
    (SectorShade S1, SectorShade S2, SectorShade S3) LastShades,
    double? Interval,
    int PositionsGained,
    IReadOnlyList<FieldLap> Laps)
{
    /// <summary>Seconds to the leader: the game's, else from the gaps to the player (AC gives only those); null for the leader or when unknown.</summary>
    public double? GapToLeader { get; init; }

    /// <summary>Seconds to the player, negative = ahead (timed like <see cref="GapToLeader"/>); null for the player or when unknown.</summary>
    public double? GapToPlayer { get; init; }
}

/// <summary>The live standings: rows in position order (cars without a position last).</summary>
public sealed record StandingsView(
    SessionKey? Session,
    IReadOnlyList<StandingsRow> Rows,
    SectorTimes SessionBestSectors,
    double? SessionBestLap)
{
    public static StandingsView Empty { get; } = new(null, [], SectorTimes.Empty, null);
}
