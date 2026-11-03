using PitChief.Core.Race;

namespace PitChief.Telemetry.Field;

/// <summary>
/// Where sectors 1 and 2 end on this track, learned from the player's sector changes (the game says which sector the
/// player is in, not where rivals' sectors end): the midpoint of the two samples either side of each change, the median
/// of the last <see cref="Passes"/> passes.
/// </summary>
public sealed class SectorBoundaries
{
    public const int Passes = 3;

    private readonly Queue<double> _s1 = new();
    private readonly Queue<double> _s2 = new();
    private int? _lastSector;
    private double? _lastDistance;

    /// <summary>Metres from the line; null until learned.</summary>
    public double? S1End => Median(_s1);

    public double? S2End => Median(_s2);

    public bool Known => S1End is not null && S2End is not null;

    public void Observe(PlayerTelemetry p)
    {
        if (p.CurrentSectorIndex is { } sector && p.LapDistance is { } distance && _lastSector is { } last && _lastDistance is { } before)
        {
            var at = before <= distance ? (before + distance) / 2 : distance;
            if (last == 1 && sector == 2) Add(_s1, at);
            else if (last == 2 && sector == 3) Add(_s2, at);
        }

        _lastSector = p.CurrentSectorIndex;
        _lastDistance = p.LapDistance;
    }

    /// <summary>New session or track: forget everything.</summary>
    public void Reset()
    {
        _s1.Clear();
        _s2.Clear();
        _lastSector = null;
        _lastDistance = null;
    }

    private static void Add(Queue<double> q, double value)
    {
        q.Enqueue(value);
        while (q.Count > Passes) q.Dequeue();
    }

    private static double? Median(Queue<double> q)
    {
        if (q.Count == 0) return null;
        var sorted = q.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
    }
}
