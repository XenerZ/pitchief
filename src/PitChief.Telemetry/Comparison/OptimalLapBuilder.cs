using PitChief.Core.Race;
using PitChief.Telemetry.Live;

namespace PitChief.Telemetry.Comparison;

/// <summary>Where one mini-sector of the optimal lap comes from.</summary>
public sealed record OptimalSource(int Sector, string DriverName, int LapNumber, ComparableSource Source, double SectorSeconds);

/// <summary>The optimal lap (spec §4.1) and the source of each of its mini-sectors.</summary>
public sealed record OptimalLap(ComparableLap Lap, IReadOnlyList<OptimalSource> Sources);

/// <summary>
/// The optimal lap: for each of the <see cref="MiniSectors.Count"/> mini-sectors the fastest pass among the suitable laps
/// (valid, coverage ≥ <see cref="TelemetryService.AnalysisCoverage"/>, a time at every grid point of that mini-sector),
/// its grid points stitched together (the line may jump at a joint), times running on from the previous mini-sector.
/// </summary>
public static class OptimalLapBuilder
{
    public const int MinLaps = 2;

    /// <summary>Null with fewer than <see cref="MinLaps"/> suitable laps or a mini-sector no lap covers.</summary>
    public static OptimalLap? Build(IReadOnlyList<ComparableLap> laps, double trackLength)
    {
        var suitable = laps.Where(l => l.Valid && l.Coverage >= TelemetryService.AnalysisCoverage && l.Points.Count > 0).ToList();
        if (suitable.Count < MinLaps || trackLength <= 0) return null;
        var n = suitable.Min(l => l.Points.Count);
        var slice = trackLength / MiniSectors.Count;

        var best = new (ComparableLap Lap, double Start, double Seconds)[MiniSectors.Count];
        for (var k = 0; k < MiniSectors.Count; k++)
        {
            var (start, end) = (k * slice, (k + 1) * slice);
            (ComparableLap Lap, double Start, double Seconds)? pick = null;
            foreach (var lap in suitable)
            {
                if (!Covers(lap, start, end, n)) continue;
                var t0 = MiniSectors.TimeAt(lap.Points, start, lap.LapTimeSeconds, trackLength);
                var t1 = MiniSectors.TimeAt(lap.Points, end, lap.LapTimeSeconds, trackLength);
                var seconds = t1 - t0;
                if (!double.IsFinite(seconds) || seconds <= 0) continue;
                if (pick is null || seconds < pick.Value.Seconds) pick = (lap, t0, seconds);
            }
            if (pick is not { } chosen) return null;
            best[k] = chosen;
        }

        var startOf = new double[MiniSectors.Count];
        for (var k = 1; k < MiniSectors.Count; k++) startOf[k] = startOf[k - 1] + best[k - 1].Seconds;

        var points = new Laps.LapPoint[n];
        for (var i = 0; i < n; i++)
        {
            var d = i * trackLength / n;
            var k = Math.Min((int)(d / slice), MiniSectors.Count - 1);
            var (lap, t0, _) = best[k];
            var p = lap.Points[i];
            points[i] = p with { Distance = (float)d, Time = (float)(startOf[k] + (p.Time - t0)) };
        }

        var sources = best.Select((b, k) => new OptimalSource(k, b.Lap.DriverName, b.Lap.Number, b.Lap.Source, b.Seconds)).ToList();
        var total = best.Sum(b => b.Seconds);
        var optimal = new ComparableLap(ComparableSource.Optimal, 0, 0, "Optimal", suitable[0].Car, null, 0, total,
            SectorTimes.Empty, true, points);
        return new OptimalLap(optimal, sources);
    }

    /// <summary>Every grid point from the slice's start to its end has a time.</summary>
    private static bool Covers(ComparableLap lap, double start, double end, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var d = lap.Points[i].Distance;
            if (d >= start && d <= end && !float.IsFinite(lap.Points[i].Time)) return false;
        }
        return true;
    }
}
