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
    /// <summary>Finished laps kept per driver for <see cref="Completed"/>.</summary>
    public const int KeptLaps = 5;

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
        public readonly Dictionary<int, SectorTimes> Completed = [];
    }

    public void Observe(string driverKey, double lapDistance, DateTimeOffset at, int lap)
    {
        if (!_cars.TryGetValue(driverKey, out var car))
        {
            _cars[driverKey] = new Car { Distance = lapDistance, At = at, Lap = lap };
            return;
        }

        var dt = (at - car.At).TotalSeconds;
        if (dt <= 0) return;

        if (lapDistance < car.Distance / 2)
        {
            // Over the line: the distance after it at the speed the car had before it.
            var line = car.SpeedMs is > 0 and var v
                ? Clamp(at.AddSeconds(-lapDistance / v), car.At, at)
                : car.At.AddSeconds(dt / 2);
            if (car.LapStart is { } start)
            {
                car.Completed[car.Lap] = Sectors(start, car.S1At, car.S2At, line);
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
                if (car.S1At is not null) car.S2At ??= Crossing(boundaries.S2End, car, lapDistance, at);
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
        => _cars.TryGetValue(driverKey, out var car) && car.Completed.TryGetValue(lap, out var s) ? s : null;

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
