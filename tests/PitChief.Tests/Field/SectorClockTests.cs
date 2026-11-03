using PitChief.Core.Race;
using PitChief.Telemetry.Field;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Field;

public sealed class SectorClockTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private static PlayerTelemetry Player(double distance, int sector) => new() { LapDistance = distance, CurrentSectorIndex = sector };

    /// <summary>Boundaries at 1000 m and 2000 m, learned from one player pass (midpoint of the samples either side).</summary>
    private static SectorBoundaries Boundaries(double s1End = 1000, double s2End = 2000)
    {
        var b = new SectorBoundaries();
        b.Observe(Player(s1End - 5, 1));
        b.Observe(Player(s1End + 5, 2));
        b.Observe(Player(s2End - 5, 2));
        b.Observe(Player(s2End + 5, 3));
        return b;
    }

    /// <summary>A rival lapping a 3000 m track at 50 m/s, sampled every 0.2 s from 2900 m on lap 1 to <paramref name="until"/> on lap 2.</summary>
    private static void Lap(SectorClock clock, string key = "R", double until = 3100)
    {
        var at = T0;
        for (var d = 2900.0; d <= until; d += 10, at = at.AddSeconds(0.2))
            clock.Observe(key, d % 3000, at, d < 3000 ? 1 : d < 6000 ? 2 : 3);
    }

    [Fact]
    public void Boundaries_are_learned_from_player_sector_changes()
    {
        var b = new SectorBoundaries();
        Assert.False(b.Known);

        foreach (var (s1, s2) in new[] { (1010.0, 2000.0), (1030.0, 2010.0), (1012.0, 2004.0), (1500.0, 2006.0) })
        {
            b.Observe(Player(0, 1));
            b.Observe(Player(s1 - 2, 1));
            b.Observe(Player(s1 + 2, 2));
            b.Observe(Player(s2 - 2, 2));
            b.Observe(Player(s2 + 2, 3));
            b.Observe(Player(2900, 3));
        }

        Assert.True(b.Known);
        Assert.Equal(1030, b.S1End!.Value, 3);   // median of the last 3 passes: 1030, 1012, 1500
        Assert.Equal(2006, b.S2End!.Value, 3);   // 2010, 2004, 2006

        b.Reset();
        Assert.False(b.Known);
        Assert.Null(b.S1End);
    }

    [Fact]
    public void Unknown_boundaries_give_empty_sectors()
    {
        var clock = new SectorClock(new SectorBoundaries());

        Lap(clock, until: 2900 + 3000 + 100);

        Assert.Equal(SectorTimes.Empty, clock.Current("R"));
        Assert.Equal(SectorTimes.Empty, clock.Completed("R", 2));
        Assert.Null(clock.Completed("R", 1));   // its start was never seen
        Assert.Equal(SectorTimes.Empty, clock.Current("nobody"));
    }

    [Fact]
    public void Crossings_are_interpolated_between_samples()
    {
        var clock = new SectorClock(Boundaries());
        clock.Observe("R", 2995, T0, 1);
        clock.Observe("R", 5, T0.AddSeconds(0.2), 2);      // line at t0 + 0.1 (5 m at 50 m/s)
        clock.Observe("R", 990, T0.AddSeconds(19.9), 2);
        clock.Observe("R", 1010, T0.AddSeconds(20.1), 2);  // 1000 m at t0 + 20.0

        Assert.Equal(19.9, clock.Current("R").S1!.Value, 3);
        Assert.Null(clock.Current("R").S2);
    }

    [Fact]
    public void Three_sectors_add_up_to_the_lap_time()
    {
        var clock = new SectorClock(Boundaries());

        Lap(clock, until: 2900 + 3000 + 100);

        var s = clock.Completed("R", 2)!;
        Assert.Equal(20, s.S1!.Value, 3);   // 1000 m at 50 m/s
        Assert.Equal(20, s.S2!.Value, 3);
        Assert.Equal(20, s.S3!.Value, 3);
        Assert.Equal(60, s.Total!.Value, 3);
        Assert.Equal(SectorTimes.Empty, clock.Current("R"));   // lap 3 has just started
    }

    [Fact]
    public async Task Ac_field_recording_gives_opponent_sectors()
    {
        var boundaries = new SectorBoundaries();
        var clock = new SectorClock(boundaries);
        var reported = new Dictionary<(string Key, int Lap), double>();

        foreach (var s in await SimHubRecording.SnapshotsAsync(SimHubRecording.AcField))
        {
            if (s.Player is { } p) boundaries.Observe(p);
            foreach (var d in s.Drivers.Where(d => !d.IsPlayer && d.LapDistance is not null && d.Lap is not null))
            {
                clock.Observe(d.Key, d.LapDistance!.Value, s.ReceivedAt, d.Lap!.Value);
                if (d.LastLap is { } last) reported[(d.Key, d.Lap.Value - 1)] = last;
            }
        }

        Assert.True(boundaries.Known);
        var checkedLaps = 0;
        foreach (var ((key, lap), lastLap) in reported)
        {
            if (clock.Completed(key, lap) is not { Total: { } total } sectors) continue;
            Assert.All(new[] { sectors.S1, sectors.S2, sectors.S3 }, x => Assert.InRange(x!.Value, 10, 40));
            Assert.InRange(total, lastLap - 0.3, lastLap + 0.3);
            checkedLaps++;
        }
        Assert.True(checkedLaps >= 4, $"only {checkedLaps} rival laps had three sectors");
    }
}
