namespace PitChief.Core.Race;

/// <summary>Times of the three sectors of one lap in seconds; null where the game gave none.</summary>
public sealed record SectorTimes(double? S1, double? S2, double? S3)
{
    public static SectorTimes Empty { get; } = new(null, null, null);

    /// <summary>The lap time the sectors add up to, when all three are known.</summary>
    public double? Total => S1 + S2 + S3;
}
