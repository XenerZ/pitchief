using PitChief.Telemetry.Field;

namespace PitChief.Tests.Field;

public sealed class GapTimerTests
{
    private const double L = 1000;
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Drives a car at 50 m/s from <paramref name="start"/> (metres of race distance, may be negative) every 100 ms,
    /// reporting the lap counter the way AC does at the start: it does not count the first crossing of the line.</summary>
    private static void Drive(GapTimer timer, string key, double start, int lapAtStart, double seconds, Func<double, int>? lapOf = null)
    {
        for (var t = 0.0; t <= seconds + 1e-9; t += 0.1)
        {
            var race = start + 50 * t;
            var within = ((race % L) + L) % L;
            var lap = lapOf?.Invoke(race) ?? lapAtStart;
            timer.Observe(key, lap, within, L, T0.AddSeconds(t));
        }
    }

    [Fact]
    public void Car_gridded_behind_the_line_is_not_counted_a_lap_ahead()
    {
        // AC: cars behind the line start at 99.6 % on lap 1; crossing it resets the distance but not the counter. The
        // car ahead on the grid (0.01 %) is 10 m ahead, i.e. 0.2 s, and stays 0.2 s ahead.
        var timer = new GapTimer();
        static int Ac(double race) => race < L ? 1 : 2; // the counter: 1 until the first full lap after the start
        Drive(timer, "front", 0.1, 1, 30, Ac);
        Drive(timer, "back", -9.9, 1, 30, race => race < L ? 1 : 2);

        Assert.True(timer.Distance("back") < timer.Distance("front"));
        Assert.Equal(0.2, timer.Behind("back", "front")!.Value, 2);
    }

    [Fact]
    public void Counter_lagging_the_distance_reset_by_a_packet_keeps_the_distance_continuous()
    {
        // AC every lap: the distance resets a packet before the counter; the race distance must not jump either way.
        var timer = new GapTimer();
        Drive(timer, "a", 900, 1, 6, race => race < L + 6 ? 1 : 2); // counter 6 m (a packet) late
        Drive(timer, "b", 850, 1, 6, race => race < L + 6 ? 1 : 2);
        Assert.Equal(1.0, timer.Behind("b", "a")!.Value, 2);
    }
}
