using PitChief.Core.Race;

namespace PitChief.Telemetry.Field;

/// <summary>
/// Times rivals' sectors from their lap distance (AC gives no opponent sectors): the moment a car crosses a
/// <see cref="SectorBoundaries"/> boundary is interpolated linearly between the two samples either side. The line is
/// crossed when the distance wraps (drops by more than half); the game's lap counter may change a packet later, so the
/// finished lap is the one the car was on before the wrap.
/// </summary>
public sealed class SectorClock(SectorBoundaries boundaries)
{
    /// <summary>A lap timed line to line: its sectors (null where a crossing was not seen), its time and when it ended.</summary>
    public sealed record ClockLap(SectorTimes Sectors, double LapTimeSeconds, DateTimeOffset End);

    /// <summary>Finished laps kept per driver for <see cref="Completed"/>.</summary>
    public const int KeptLaps = 5;

    /// <summary>A drop in distance smaller than this is jitter or a car backing up, never the line.</summary>
    private const double MinWrapMetres = 100;

    /// <summary>The line is crossed from the last to the first this share of the lap.</summary>
    private const double LineShare = 0.15;

    private readonly Dictionary<string, Car> _cars = [];

    private sealed class Car
    {
        public double Distance;
        public DateTimeOffset At;
        public int Lap;
        public double? SpeedMs;

        /// <summary>Null until a line crossing is seen: the lap's start is unknown.</summary>
        public DateTimeOffset? LapStart;
        public DateTimeOffset? S1At;
        public DateTimeOffset? S2At;
        public readonly Dictionary<int, ClockLap> Completed = [];
        public ClockLap? Last;
    }

    /// <param name="trackLength">When known, a wrap that does not go from the last to the first 15 % of the lap is a jump
    /// (return to the pits, a reset), not the line: the lap in progress becomes untimed.</param>
    public void Observe(string driverKey, double lapDistance, DateTimeOffset at, int lap, double? trackLength = null)
    {
        if (!_cars.TryGetValue(driverKey, out var car))
        {
            _cars[driverKey] = new Car { Distance = lapDistance, At = at, Lap = lap };
            return;
        }

        var dt = (at - car.At).TotalSeconds;
        if (dt <= 0) return;

        var wrapped = lapDistance < car.Distance / 2 && car.Distance - lapDistance > MinWrapMetres;
        if (wrapped && trackLength is { } length && (car.Distance < (1 - LineShare) * length || lapDistance > LineShare * length))
        {
            car.LapStart = car.S1At = car.S2At = null;
            car.SpeedMs = null;
        }
        else if (wrapped)
        {
            // Over the line: the distance after it at the speed the car had before it.
            var line = car.SpeedMs is > 0 and var v
                ? Clamp(at.AddSeconds(-lapDistance / v), car.At, at)
                : car.At.AddSeconds(dt / 2);
            if (car.LapStart is { } start)
            {
                car.Last = car.Completed[car.Lap] = new ClockLap(Sectors(start, car.S1At, car.S2At, line), (line - start).TotalSeconds, line);
                if (car.Completed.Count > KeptLaps) car.Completed.Remove(car.Completed.Keys.Min());
            }
            car.LapStart = line;
            car.S1At = car.S2At = null;
            car.SpeedMs = null;
        }
        else
        {
            if (car.LapStart is not null)
            {
                car.S1At ??= Crossing(boundaries.S1End, car, lapDistance, at);
                car.S2At ??= Crossing(boundaries.S2End, car, lapDistance, at);
            }
            car.SpeedMs = lapDistance > car.Distance ? (lapDistance - car.Distance) / dt : null;
        }

        car.Distance = lapDistance;
        car.At = at;
        car.Lap = lap;
    }

    /// <summary>The finished sectors of the lap the driver is on; empty when none (or the boundaries are not known yet).</summary>
    public SectorTimes Current(string driverKey)
        => _cars.TryGetValue(driverKey, out var car) && car.LapStart is { } start
            ? Sectors(start, car.S1At, car.S2At, null)
            : SectorTimes.Empty;

    /// <summary>
    /// Sectors of a finished lap (<paramref name="lap"/> = the game's lap number while it was driven); null when its start
    /// or end was not seen, a sector null where a boundary crossing was not.
    /// </summary>
    public SectorTimes? Completed(string driverKey, int lap)
        => _cars.TryGetValue(driverKey, out var car) && car.Completed.TryGetValue(lap, out var s) ? s.Sectors : null;

    /// <summary>The driver's latest lap timed line to line, whatever the game's lap counter said; null when none.</summary>
    public ClockLap? LastCompleted(string driverKey) => _cars.TryGetValue(driverKey, out var car) ? car.Last : null;

    /// <summary>When the driver last crossed the line; null when not seen.</summary>
    public DateTimeOffset? LapStart(string driverKey) => _cars.TryGetValue(driverKey, out var car) ? car.LapStart : null;

    /// <summary>The driver left (or jumped): the next lap starts unknown, nothing is carried over.</summary>
    public void Forget(string driverKey) => _cars.Remove(driverKey);

    public void Reset() => _cars.Clear();

    private static DateTimeOffset? Crossing(double? boundary, Car car, double distance, DateTimeOffset at)
    {
        if (boundary is not { } b || !(car.Distance < b && b <= distance)) return null;
        var f = (b - car.Distance) / (distance - car.Distance);
        return car.At + (at - car.At) * f;
    }

    private static SectorTimes Sectors(DateTimeOffset start, DateTimeOffset? s1, DateTimeOffset? s2, DateTimeOffset? end)
    {
        double? Span(DateTimeOffset? from, DateTimeOffset? to) => from is { } f && to is { } t ? (t - f).TotalSeconds : null;
        var s = new SectorTimes(Span(start, s1), Span(s1, s2), Span(s2, end));
        return s == SectorTimes.Empty ? SectorTimes.Empty : s;
    }

    private static DateTimeOffset Clamp(DateTimeOffset t, DateTimeOffset min, DateTimeOffset max) => t < min ? min : t > max ? max : t;
}
