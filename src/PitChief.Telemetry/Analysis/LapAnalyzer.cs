using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Analysis;

public interface ILapAnalyzer
{
    LapComparison Compare(IReadOnlyList<LapPoint> lap, IReadOnlyList<LapPoint> reference, IReadOnlyList<Corner> corners);
}

public sealed class LapAnalyzer : ILapAnalyzer
{
    public const double BrakeEarlierMeters = 8;
    public const double ApexSlowerKmh = 3;
    public const double ThrottleLaterMeters = 8;
    public const double ExitLossSeconds = 0.05;
    private const int ApexHalfWidth = 5;

    public LapComparison Compare(IReadOnlyList<LapPoint> lap, IReadOnlyList<LapPoint> reference, IReadOnlyList<Corner> corners)
    {
        var n = Math.Min(lap.Count, reference.Count);
        var delta = new double[n];
        for (var i = 0; i < n; i++) delta[i] = lap[i].Time - reference[i].Time;

        var result = new List<CornerComparison>(corners.Count);
        if (n >= 2)
        {
            // A rival's lap has no pedal data: then both laps are read from their speed alone, the same way (spec §2.3).
            var fromSpeed = !HasPedals(lap) || !HasPedals(reference);
            foreach (var corner in corners)
                result.Add(CompareCorner(lap, reference, delta, corner, n, fromSpeed));
        }

        return new LapComparison(delta, result.OrderByDescending(c => c.TimeLossSeconds).ToList());
    }

    private static CornerComparison CompareCorner(
        IReadOnlyList<LapPoint> a, IReadOnlyList<LapPoint> b, double[] delta, Corner corner, int n, bool fromSpeed)
    {
        var entry = CornerDetector.Wrap(corner.EntryIndex, n);
        var exit = CornerDetector.Wrap(corner.ExitIndex, n);
        var loss = delta[exit] - delta[entry];
        if (exit < entry) loss += delta[n - 1]; // crossing the line: delta accumulates over the lap boundary

        var apex = CornerDetector.Wrap(corner.ApexIndex, n);
        var lengthA = TrackLength(a, n);
        var lengthB = TrackLength(b, n);

        var markersA = fromSpeed ? SpeedMarkers.Find(a, corner) : default;
        var markersB = fromSpeed ? SpeedMarkers.Find(b, corner) : default;

        double? brake = null;
        double? throttle = null;
        if (fromSpeed)
        {
            // Signed distances from the corner's apex: a lap's own minimum and pick-up may lie either side of it.
            if (markersA.BrakeIndex is { } ba && markersB.BrakeIndex is { } bb)
                brake = Signed(a[apex].Distance - a[ba].Distance, lengthA) - Signed(b[apex].Distance - b[bb].Distance, lengthB);
            if (markersA.ThrottleIndex is { } ta && markersB.ThrottleIndex is { } tb)
                throttle = Signed(a[ta].Distance - a[apex].Distance, lengthA) - Signed(b[tb].Distance - b[apex].Distance, lengthB);
        }
        else
        {
            var brakeA = CornerDetector.FindBrakeOffset(a, apex);
            var brakeB = CornerDetector.FindBrakeOffset(b, apex);
            if (brakeA is not null && brakeB is not null)
            {
                // Distance before the apex: larger = earlier braking.
                brake = BackDistance(a, apex, brakeA.Value, n, lengthA) - BackDistance(b, apex, brakeB.Value, n, lengthB);
            }

            var thrA = CornerDetector.FindThrottleOffset(a, apex);
            var thrB = CornerDetector.FindThrottleOffset(b, apex);
            if (thrA is not null && thrB is not null)
            {
                throttle = ForwardDistance(a, apex, thrA.Value, n, lengthA) - ForwardDistance(b, apex, thrB.Value, n, lengthB);
            }
        }

        var apexDiff = ApexSpeed(a, apex, n) - ApexSpeed(b, apex, n);

        var comments = new List<CornerComment>();
        // From speed, a point is known to one grid step only: one step of difference is not a remark (11 m on 5.5 km).
        var minMeters = fromSpeed ? 2 * lengthA / n : 0;
        if (brake is { } earlier && earlier >= Math.Max(BrakeEarlierMeters, minMeters)) comments.Add(new CornerComment(CornerCommentKind.BrakesEarlier, earlier));
        if (apexDiff <= -ApexSlowerKmh) comments.Add(new CornerComment(CornerCommentKind.SlowerAtApex, -apexDiff));
        if (throttle is { } later && later >= Math.Max(ThrottleLaterMeters, minMeters)) comments.Add(new CornerComment(CornerCommentKind.LaterOnThrottle, later));
        if (comments.Count == 0 && loss > ExitLossSeconds) comments.Add(new CornerComment(CornerCommentKind.LosesOnExit, 0));

        return new CornerComparison(corner, loss, brake, throttle, apexDiff, comments);
    }

    /// <summary>A distance along the lap wrapped into (−length/2, length/2].</summary>
    private static double Signed(double d, double length)
    {
        while (d > length / 2) d -= length;
        while (d <= -length / 2) d += length;
        return d;
    }

    private static bool HasPedals(IReadOnlyList<LapPoint> lap)
        => lap.Any(p => float.IsFinite(p.Brake)) && lap.Any(p => float.IsFinite(p.Throttle));

    private static double TrackLength(IReadOnlyList<LapPoint> p, int n)
        => p[n - 1].Distance + (p[n - 1].Distance - p[n - 2].Distance);

    private static double BackDistance(IReadOnlyList<LapPoint> p, int apex, int offset, int n, double length)
    {
        var d = p[apex].Distance - p[CornerDetector.Wrap(apex - offset, n)].Distance;
        return d < 0 ? d + length : d;
    }

    private static double ForwardDistance(IReadOnlyList<LapPoint> p, int apex, int offset, int n, double length)
    {
        var d = p[CornerDetector.Wrap(apex + offset, n)].Distance - p[apex].Distance;
        return d < 0 ? d + length : d;
    }

    private static double ApexSpeed(IReadOnlyList<LapPoint> p, int apex, int n)
    {
        var min = double.MaxValue;
        for (var k = -ApexHalfWidth; k <= ApexHalfWidth; k++)
        {
            var v = p[CornerDetector.Wrap(apex + k, n)].SpeedKmh;
            if (!float.IsNaN(v) && v < min) min = v;
        }

        return min == double.MaxValue ? double.NaN : min;
    }
}
