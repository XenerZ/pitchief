using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Comparison;

/// <summary>Grid indices of a corner's braking point, minimum and throttle point; null where the speed does not show one.</summary>
public readonly record struct CornerMarkers(int? BrakeIndex, int ApexIndex, int? ThrottleIndex);

/// <summary>
/// Braking, minimum and throttle points from the speed alone (rivals have no pedal data), so a player's lap and a rival's
/// are read the same way (spec §2.3): braking starts where the speed leaves the top speed before the corner by more than
/// <see cref="BrakeDropKmh"/>; the minimum is the lowest speed in the corner; the throttle point is the last point at the
/// minimum before the speed rises for good by <see cref="ThrottleRiseKmh"/>.
/// </summary>
public static class SpeedMarkers
{
    public const double BrakeDropKmh = 5;
    public const double ThrottleRiseKmh = 3;

    /// <summary>A point this close to the top speed is still "before braking" (noise on the straight).</summary>
    private const double TopToleranceKmh = 3;

    /// <summary>A rise counts when it holds for this many points (~30 m on a 3 km track).</summary>
    private const int Sustain = 5;

    public static CornerMarkers Find(IReadOnlyList<LapPoint> lap, Corner corner)
    {
        var n = lap.Count;
        if (n < 2) return new CornerMarkers(null, corner.ApexIndex, null);

        var apex = -1;
        var vApex = double.MaxValue;
        var span = CornerDetector.Wrap(corner.ExitIndex - corner.EntryIndex, n);
        for (var k = 0; k <= span; k++)
        {
            var i = CornerDetector.Wrap(corner.EntryIndex + k, n);
            var v = lap[i].SpeedKmh;
            if (float.IsFinite(v) && v < vApex) { vApex = v; apex = i; }
        }
        if (apex < 0) return new CornerMarkers(null, corner.ApexIndex, null);

        return new CornerMarkers(Brake(lap, apex, vApex, n), apex, Throttle(lap, apex, vApex, n));
    }

    private static int? Brake(IReadOnlyList<LapPoint> lap, int apex, double vApex, int n)
    {
        var top = vApex;
        for (var k = 1; k <= CornerDetector.MaxSearch; k++)
        {
            var v = lap[CornerDetector.Wrap(apex - k, n)].SpeedKmh;
            if (!float.IsFinite(v)) continue;
            if (v > top) top = v;
            else if (top - v > BrakeDropKmh) break;   // back past the straight: the previous corner
        }
        if (top - vApex <= BrakeDropKmh) return null;

        for (var k = 1; k <= CornerDetector.MaxSearch; k++)
        {
            var i = CornerDetector.Wrap(apex - k, n);
            if (float.IsFinite(lap[i].SpeedKmh) && lap[i].SpeedKmh >= top - TopToleranceKmh) return i;
        }
        return null;
    }

    private static int? Throttle(IReadOnlyList<LapPoint> lap, int apex, double vApex, int n)
    {
        var rise = vApex + ThrottleRiseKmh;
        for (var k = 1; k <= CornerDetector.MaxSearch; k++)
        {
            if (!Holds(k)) continue;

            // Back from the rise to the last point still at the minimum.
            for (var j = k; j > 0; j--)
                if (lap[CornerDetector.Wrap(apex + j, n)].SpeedKmh <= vApex + 1) return CornerDetector.Wrap(apex + j, n);
            return apex;
        }
        return null;

        bool Holds(int k)
        {
            for (var s = 0; s < Sustain; s++)
            {
                var v = lap[CornerDetector.Wrap(apex + k + s, n)].SpeedKmh;
                if (!float.IsFinite(v) || v < rise) return false;
            }
            return true;
        }
    }
}
