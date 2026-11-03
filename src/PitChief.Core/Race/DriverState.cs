namespace PitChief.Core.Race;

/// <summary>One car in the session (the player's included). Distances metres, speeds m/s, times and gaps seconds.</summary>
public sealed record DriverState
{
    /// <summary>Unique within the session snapshot.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    public string? Number { get; init; }

    public string? Car { get; init; }

    public string? CarClass { get; init; }

    public bool IsPlayer { get; init; }

    public int? Position { get; init; }

    public int? ClassPosition { get; init; }

    public int? StartPosition { get; init; }

    public int? Lap { get; init; }

    public double? LapDistance { get; init; }

    public double? X { get; init; }

    public double? Z { get; init; }

    public double? SpeedMs { get; init; }

    public SectorTimes CurrentSectors { get; init; } = SectorTimes.Empty;

    public SectorTimes LastSectors { get; init; } = SectorTimes.Empty;

    public SectorTimes BestSectors { get; init; } = SectorTimes.Empty;

    public double? LastLap { get; init; }

    public double? BestLap { get; init; }

    public double? GapToLeader { get; init; }

    /// <summary>Negative: the car is ahead of the player.</summary>
    public double? GapToPlayer { get; init; }

    public int? LapsDown { get; init; }

    public bool InPit { get; init; }

    public bool InPitLane { get; init; }

    public int? PitStops { get; init; }

    public string? Tyre { get; init; }

    public bool Connected { get; init; } = true;

    public bool Finished { get; init; }

    /// <summary>Did not finish (retired).</summary>
    public bool Retired { get; init; }
}
