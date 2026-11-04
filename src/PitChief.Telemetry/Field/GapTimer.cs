namespace PitChief.Telemetry.Field;

/// <summary>
/// Times the gaps between cars the way the game does: how long ago the car ahead was where the car behind is now. Works
/// on race distance (laps × track length + lap distance), corrected when the lap count and the lap distance reset a
/// packet apart (AC: distance first, LMU: count first). SimHub's own gaps are estimates up to ~2 s off (AC recording).
/// </summary>
public sealed class GapTimer
{
    /// <summary>How far back positions are kept; a longer gap (a lapped car) is not timed.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(3);

    /// <summary>A car not seen for this long starts a fresh history (it left, or jumped).</summary>
    public static readonly TimeSpan Absence = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the lap counter may lag (or lead) the distance reset. A correction still standing after this is not a lag:
    /// the counter is right and the earlier distances were a lap off (AC: a car gridded behind the line crosses it without
    /// the counter counting), so the car's history is moved onto the counter.
    /// </summary>
    public static readonly TimeSpan CounterLag = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, Car> _cars = [];

    private sealed class Car
    {
        public readonly List<(double Distance, DateTimeOffset At)> History = [];
        public double Offset;
        public DateTimeOffset OffsetSince;
    }

    public void Observe(string driverKey, int lap, double lapDistance, double trackLength, DateTimeOffset at)
    {
        if (trackLength <= 0) return;
        if (!_cars.TryGetValue(driverKey, out var car)) _cars[driverKey] = car = new Car();

        if (car.History.Count > 0)
        {
            var lastAt = car.History[^1].At;
            if (at <= lastAt) return;
            if (at - lastAt > Absence)
            {
                car.History.Clear();
                car.Offset = 0;
            }
        }

        var distance = (lap - 1) * trackLength + lapDistance + car.Offset;
        if (car.History.Count > 0)
        {
            var last = car.History[^1].Distance;
            while (distance - last > trackLength / 2) { distance -= trackLength; car.Offset -= trackLength; }
            while (distance - last < -trackLength / 2) { distance += trackLength; car.Offset += trackLength; }
        }

        if (car.Offset == 0) car.OffsetSince = at;
        else if (at - car.OffsetSince > CounterLag)
        {
            for (var i = 0; i < car.History.Count; i++) car.History[i] = (car.History[i].Distance - car.Offset, car.History[i].At);
            distance -= car.Offset;
            car.Offset = 0;
            car.OffsetSince = at;
        }

        car.History.Add((distance, at));
        var keepFrom = at - Window;
        var drop = 0;
        while (drop < car.History.Count - 1 && car.History[drop].At < keepFrom) drop++;
        if (drop > 0) car.History.RemoveRange(0, drop);
    }

    /// <summary>Race distance of the car's latest sample (comparable between cars); null when not seen.</summary>
    public double? Distance(string driverKey)
        => _cars.TryGetValue(driverKey, out var car) && car.History.Count > 0 ? car.History[^1].Distance : null;

    /// <summary>
    /// Seconds since <paramref name="aheadKey"/> was where <paramref name="behindKey"/> is now (at the latter's latest
    /// sample); null when either is unknown or the car ahead was not seen there within <see cref="Window"/>.
    /// </summary>
    public double? Behind(string behindKey, string aheadKey)
    {
        if (!_cars.TryGetValue(behindKey, out var behind) || behind.History.Count == 0) return null;
        if (!_cars.TryGetValue(aheadKey, out var ahead) || ahead.History.Count < 2) return null;
        var (target, now) = behind.History[^1];

        var h = ahead.History;
        for (var i = h.Count - 1; i > 0; i--)
        {
            var (d0, t0) = h[i - 1];
            var (d1, t1) = h[i];
            if (!(d0 < target && target <= d1)) continue;
            var passed = t0 + (t1 - t0) * ((target - d0) / (d1 - d0));
            var gap = (now - passed).TotalSeconds;
            return gap >= 0 ? gap : null;
        }
        return null;
    }

    public void Reset() => _cars.Clear();
}
