using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Analysis;

/// <summary>What the coach suggests for one loss.</summary>
public enum CoachRule
{
    /// <summary>A brakes earlier than B: brake later.</summary>
    BrakeLater,

    /// <summary>A is slower at the apex: carry more speed.</summary>
    CarryApexSpeed,

    /// <summary>A gets on the throttle later: throttle earlier.</summary>
    ThrottleEarlier,

    /// <summary>The lines differ on the way in.</summary>
    DifferentLine,

    /// <summary>A mini-sector outside the corners loses time.</summary>
    LostOnStraight,
}

/// <param name="Amount">Metres (braking, throttle, line) or km/h (apex); 0 for a straight.</param>
/// <param name="FromMeters">Start of the stretch to show on the map and charts.</param>
public sealed record CoachHint(int? CornerNumber, int? MiniSector, double LossSeconds, CoachRule Rule, double Amount, double FromMeters, double ToMeters);

/// <summary>
/// The coach (spec §4.4): the <see cref="MaxHints"/> largest losses of A against B of at least <see cref="MinLossSeconds"/>
/// (corners and mini-sectors), each with the cause that weighs most — braking ≥ 8 m earlier, apex ≥ 3 km/h slower,
/// throttle ≥ 8 m later (each measured against its threshold), else how far apart the lines run from the entry to the
/// apex. A mini-sector mostly inside a losing corner is not repeated. Braking and throttle come from the comparison or,
/// without pedals on either lap, from the speed markers.
/// </summary>
public static class Coach
{
    public const double MinLossSeconds = 0.05;
    public const double LineGapMeters = 1.5;
    public const int MaxHints = 3;
    private const double BrakeMeters = 8;
    private const double ThrottleMeters = 8;
    private const double ApexKmh = 3;
    private const double ZoomMetres = 150;

    public static IReadOnlyList<CoachHint> Hints(LapComparison comparison, IReadOnlyList<MiniSector> sectors, IReadOnlyList<LapPoint> a,
        IReadOnlyList<LapPoint> b, IReadOnlyList<(CornerMarkers A, CornerMarkers? B)> markers)
    {
        var n = Math.Min(a.Count, b.Count);
        if (n < 2) return [];
        var length = a[^1].Distance + (a[^1].Distance - a[^2].Distance);

        var hints = new List<CoachHint>();
        var cornerRanges = new List<(double From, double To)>();
        for (var c = 0; c < comparison.Corners.Count; c++)
        {
            var row = comparison.Corners[c];
            if (row.TimeLossSeconds < MinLossSeconds) continue;
            var corner = row.Corner;
            var entry = CornerDetector.Wrap(corner.EntryIndex, n);
            var apex = CornerDetector.Wrap(corner.ApexIndex, n);
            var exit = CornerDetector.Wrap(corner.ExitIndex, n);
            var (from, to) = a[exit].Distance > a[entry].Distance
                ? (a[entry].Distance, a[exit].Distance)
                : (a[apex].Distance - ZoomMetres, a[apex].Distance + ZoomMetres);
            cornerRanges.Add((from, to));

            var mk = c < markers.Count ? markers[c] : default;
            var brake = row.BrakePointDiffMeters ?? MarkerDiff(a, b, mk.A.BrakeIndex, mk.B?.BrakeIndex, apex, length, before: true);
            var throttle = row.ThrottlePointDiffMeters ?? MarkerDiff(a, b, mk.A.ThrottleIndex, mk.B?.ThrottleIndex, apex, length, before: false);

            var causes = new List<(CoachRule Rule, double Amount, double Weight)>();
            if (brake is { } br && br >= BrakeMeters) causes.Add((CoachRule.BrakeLater, br, br / BrakeMeters));
            if (-row.ApexSpeedDiffKmh >= ApexKmh) causes.Add((CoachRule.CarryApexSpeed, -row.ApexSpeedDiffKmh, -row.ApexSpeedDiffKmh / ApexKmh));
            if (throttle is { } th && th >= ThrottleMeters) causes.Add((CoachRule.ThrottleEarlier, th, th / ThrottleMeters));

            if (causes.Count > 0)
            {
                var top = causes.MaxBy(x => x.Weight);
                hints.Add(new CoachHint(corner.Number, null, row.TimeLossSeconds, top.Rule, top.Amount, from, to));
            }
            else if (LineGap(a, b, entry, apex, n) is var gap && gap >= LineGapMeters)
            {
                hints.Add(new CoachHint(corner.Number, null, row.TimeLossSeconds, CoachRule.DifferentLine, gap, from, to));
            }
            // No cause found: no hint (its mini-sector is still not reported as a straight).
        }

        foreach (var s in sectors)
        {
            if (s.DiffSeconds < MinLossSeconds) continue;
            var width = s.EndMeters - s.StartMeters;
            if (width <= 0 || cornerRanges.Any(r => Overlap(r, (s.StartMeters, s.EndMeters)) > 0.5 * width)) continue;
            hints.Add(new CoachHint(null, s.Index, s.DiffSeconds, CoachRule.LostOnStraight, 0, s.StartMeters, s.EndMeters));
        }

        return [.. hints.OrderByDescending(h => h.LossSeconds).Take(MaxHints)];
    }

    /// <summary>
    /// How much earlier (before the apex: braking) or later (after it: throttle) A's mark is than B's, in metres; null
    /// when either lap has no such mark.
    /// </summary>
    private static double? MarkerDiff(IReadOnlyList<LapPoint> a, IReadOnlyList<LapPoint> b, int? markA, int? markB, int apex, double length, bool before)
    {
        if (markA is not { } ia || markB is not { } ib) return null;
        double Signed(IReadOnlyList<LapPoint> lap, int from, int to)
        {
            double d = lap[to].Distance - lap[from].Distance;
            if (d > length / 2) d -= length;
            if (d < -length / 2) d += length;
            return d;
        }
        return before ? Signed(a, ia, apex) - Signed(b, ib, apex) : Signed(a, apex, ia) - Signed(b, apex, ib);
    }

    /// <summary>The largest distance between the two lines from the corner's entry to its apex.</summary>
    private static double LineGap(IReadOnlyList<LapPoint> a, IReadOnlyList<LapPoint> b, int entry, int apex, int n)
    {
        var max = 0.0;
        for (var k = 0; k <= (apex - entry + n) % n; k++)
        {
            var i = (entry + k) % n;
            if (!float.IsFinite(a[i].X) || !float.IsFinite(b[i].X) || !float.IsFinite(a[i].Z) || !float.IsFinite(b[i].Z)) continue;
            var dx = a[i].X - b[i].X;
            var dz = a[i].Z - b[i].Z;
            max = Math.Max(max, Math.Sqrt(dx * dx + dz * dz));
        }
        return max;
    }

    private static double Overlap((double From, double To) x, (double From, double To) y)
        => Math.Max(0, Math.Min(x.To, y.To) - Math.Max(x.From, y.From));
}
