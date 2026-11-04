using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Ideal;

/// <summary>The ideal lap's time and where the car's limits came from.</summary>
public sealed record IdealSummary(double LapTime, PerformanceSource Performance, int PerformanceLaps);

/// <summary>The ideal line as a lap on the player's grid, with its summary.</summary>
public sealed record IdealLap(ComparableLap Lap, IdealSummary Summary);

/// <summary>
/// The ideal line and its speed as a <see cref="ComparableLap"/> on the player's grid (spec S3c §2.5): grid point i at
/// i·L/<see cref="RecordedLap.PointCount"/>, found through the distance along the reference line scaled to L; position,
/// speed and time between the two nearest ideal points. Pedals come from the speed profile: brake where the car brakes
/// harder than <see cref="BrakeG"/>, throttle where it accelerates or runs at its top speed; gear and steering unknown.
/// </summary>
public static class IdealLapBuilder
{
    public const double BrakeG = 0.3;
    private const double AcceleratingMs2 = 0.05;
    private const double TopSpeedMarginMs = 0.5;

    public static IdealLap Build(IdealPath path, SpeedTrace speed, CarPerformance car, double trackLength, string carName)
    {
        var m = path.Points.Count;
        var n = RecordedLap.PointCount;
        var refs = path.ReferenceDistance;
        var refTotal = refs[^1] + (m > 1 ? refs[^1] - refs[^2] : 0);
        var scale = refTotal > 0 ? trackLength / refTotal : 1;
        var top = car.TopSpeedKmh / 3.6;
        var lapTime = speed.LapTime;

        (int From, int To, double F) Locate(double d)
        {
            var target = d / scale;
            for (var j = 0; j < m; j++)
            {
                var a = refs[j];
                var b = j + 1 < m ? refs[j + 1] : refTotal + refs[0];
                if (target >= a && target < b) return (j, (j + 1) % m, b > a ? (target - a) / (b - a) : 0);
            }
            // Before the first point: between the last one and the first one of the next lap.
            var last = refs[^1];
            var first = refs[0] + refTotal;
            var t = target + refTotal;
            return (m - 1, 0, first > last ? Math.Clamp((t - last) / (first - last), 0, 1) : 0);
        }

        double TimeAt(int from, int to, double f)
        {
            var t0 = speed.Time[from];
            var t1 = to == 0 && from == m - 1 ? lapTime : speed.Time[to];
            return t0 + (t1 - t0) * f;
        }

        var start = Locate(0);
        var timeZero = TimeAt(start.From, start.To, start.F);
        var points = new LapPoint[n];
        for (var i = 0; i < n; i++)
        {
            var d = i * trackLength / n;
            var (from, to, f) = Locate(d);
            var (ax, az) = path.Points[from];
            var (bx, bz) = path.Points[to];
            var v = speed.Speed[from] + (speed.Speed[to] - speed.Speed[from]) * f;
            var along = speed.LongitudinalAcceleration[from];
            var time = ((TimeAt(from, to, f) - timeZero) % lapTime + lapTime) % lapTime;
            var braking = along < -BrakeG * CarPerformance.G;
            var throttle = !braking && (along > AcceleratingMs2 || v >= top - TopSpeedMarginMs);
            points[i] = new LapPoint((float)d, (float)time, (float)(v * 3.6), throttle ? 1 : 0, braking ? 1 : 0,
                float.NaN, float.NaN, (float)(ax + (bx - ax) * f), (float)(az + (bz - az) * f));
        }

        var lap = new ComparableLap(ComparableSource.Ideal, 0, 0, "Ideal", carName, null, 0, lapTime, SectorTimes.Empty, true, points);
        return new IdealLap(lap, new IdealSummary(lapTime, car.Source, car.Laps));
    }
}
