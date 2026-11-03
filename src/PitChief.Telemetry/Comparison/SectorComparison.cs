using PitChief.Core.Race;
using PitChief.Telemetry.Field;

namespace PitChief.Telemetry.Comparison;

/// <summary>One lap of a driver as the sector comparison reads it.</summary>
public readonly record struct DriverLap(int Number, double? LapTime, SectorTimes Sectors, FieldLapFlags Flags);

/// <summary>A driver and their laps, oldest first.</summary>
public sealed record DriverLaps(string Key, string Name, bool IsPlayer, IReadOnlyList<DriverLap> Laps);

/// <param name="TheoreticalBest">The sum of the best three sectors; null unless all three are known.</param>
/// <param name="Last">The last <see cref="SectorComparison.LastCount"/> laps, newest first.</param>
/// <param name="BestShades">Purple where the best sector is the best of everyone compared, else green (the driver's own).</param>
public sealed record SectorComparisonRow(
    string Key,
    string Name,
    bool IsPlayer,
    SectorTimes Best,
    double? TheoreticalBest,
    double? BestLap,
    IReadOnlyList<DriverLap> Last,
    (SectorShade S1, SectorShade S2, SectorShade S3) BestShades);

/// <summary>The sector comparison of up to <see cref="MaxDrivers"/> drivers (spec §3.2).</summary>
public static class SectorComparison
{
    public const int MaxDrivers = 4;
    public const int LastCount = 5;
    private const double SameTime = 0.0005;
    private const FieldLapFlags NotForBests = FieldLapFlags.Partial | FieldLapFlags.InLap | FieldLapFlags.OutLap;

    public static IReadOnlyList<SectorComparisonRow> Build(IReadOnlyList<DriverLaps> drivers)
    {
        var bests = drivers.Select(d =>
        {
            var eligible = d.Laps.Where(l => (l.Flags & NotForBests) == 0).ToList();
            var best = new SectorTimes(eligible.Min(l => l.Sectors.S1), eligible.Min(l => l.Sectors.S2), eligible.Min(l => l.Sectors.S3));
            return (Driver: d, Best: best == SectorTimes.Empty ? SectorTimes.Empty : best, BestLap: eligible.Where(l => l.LapTime is > 0).Min(l => l.LapTime));
        }).ToList();

        var top = new SectorTimes(bests.Min(b => b.Best.S1), bests.Min(b => b.Best.S2), bests.Min(b => b.Best.S3));
        return [.. bests.Select(b => new SectorComparisonRow(
            b.Driver.Key, b.Driver.Name, b.Driver.IsPlayer, b.Best, b.Best.Total, b.BestLap,
            [.. b.Driver.Laps.OrderByDescending(l => l.Number).Take(LastCount)],
            (Shade(b.Best.S1, top.S1), Shade(b.Best.S2, top.S2), Shade(b.Best.S3, top.S3))))];
    }

    private static SectorShade Shade(double? best, double? top)
        => best is not { } b ? SectorShade.None
            : top is { } t && b <= t + SameTime ? SectorShade.SessionBest
            : SectorShade.PersonalBest;

    /// <summary>The player, the fastest driver and the cars right ahead of and behind the player; at most <see cref="MaxDrivers"/>.</summary>
    public static IReadOnlyList<string> DefaultKeys(StandingsView view)
    {
        var keys = new List<string>();
        void Add(string? key)
        {
            if (key is not null && !keys.Contains(key) && keys.Count < MaxDrivers) keys.Add(key);
        }

        var me = view.Rows.FirstOrDefault(r => r.Driver.IsPlayer)?.Driver;
        Add(me?.Key);
        Add(view.Rows.Where(r => r.Driver.BestLap is > 0).MinBy(r => r.Driver.BestLap)?.Driver.Key);
        if (me?.Position is { } p)
        {
            Add(view.Rows.FirstOrDefault(r => r.Driver.Position == p - 1)?.Driver.Key);
            Add(view.Rows.FirstOrDefault(r => r.Driver.Position == p + 1)?.Driver.Key);
        }
        foreach (var row in view.Rows) Add(row.Driver.Key);
        return keys;
    }

    public static DriverLaps FromRow(StandingsRow row)
        => new(row.Driver.Key, row.Driver.Name, row.Driver.IsPlayer,
            [.. row.Laps.Select(l => new DriverLap(l.Number, l.LapTimeSeconds, l.Sectors, l.Flags))]);
}
