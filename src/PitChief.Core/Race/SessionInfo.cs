namespace PitChief.Core.Race;

/// <summary>The session as the game reports it, independent of the data source.</summary>
public sealed record SessionInfo
{
    public required string Game { get; init; }

    public required string TrackId { get; init; }

    public string TrackName { get; init; } = "";

    /// <summary>Metres.</summary>
    public double? TrackLength { get; init; }

    public SessionKind Kind { get; init; }

    /// <summary>The game's own session type name (part of the session identity).</summary>
    public string SessionTypeName { get; init; } = "";

    /// <summary>Seconds left in a timed session; null for a lap race or when unknown.</summary>
    public double? TimeLeft { get; init; }

    public int? TotalLaps { get; init; }

    public RaceFlag Flag { get; init; }

    public int? SectorCount { get; init; }

    /// <summary>The source says the session was just restarted.</summary>
    public bool Restarted { get; init; }

    /// <summary>The source's own session identifier, when it has one (changes with every session).</summary>
    public string? SourceSessionId { get; init; }
}
