using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;

namespace PitChief.Tests.Comparison;

public sealed class SectorComparisonTests
{
    private static DriverLap Lap(int number, double? time, double? s1, double? s2, double? s3, FieldLapFlags flags = FieldLapFlags.None)
        => new(number, time, new SectorTimes(s1, s2, s3), flags);

    private static DriverLaps Driver(string key, bool player, params DriverLap[] laps) => new(key, key, player, laps);

    [Fact]
    public void Best_sectors_and_theoretical_best_skip_partial_and_pit_laps()
    {
        var rows = SectorComparison.Build(
        [
            Driver("Bart", true,
                Lap(1, 70, 25, 22, 23, FieldLapFlags.Partial),
                Lap(2, 61.9, 23.3, 18.6, 20.0),
                Lap(3, 62.4, 23.1, 18.9, 20.4),
                Lap(4, 60.0, 20, 20, 20, FieldLapFlags.InLap)),
        ]);

        var me = Assert.Single(rows);
        Assert.Equal(new SectorTimes(23.1, 18.6, 20.0), me.Best);
        Assert.Equal(61.7, me.TheoreticalBest!.Value, 6);
        Assert.Equal(61.9, me.BestLap);
    }

    [Fact]
    public void Theoretical_best_needs_all_three_sectors()
    {
        var rows = SectorComparison.Build([Driver("Frison", false, Lap(2, 60.6, 22.5, 18.1, null), Lap(3, 60.5, null, null, null))]);

        var row = Assert.Single(rows);
        Assert.Null(row.TheoreticalBest);
        Assert.Equal(new SectorTimes(22.5, 18.1, null), row.Best);
        Assert.Equal(60.5, row.BestLap);
    }

    [Fact]
    public void Last_five_laps_newest_first()
    {
        var laps = Enumerable.Range(1, 8).Select(n => Lap(n, 60 + n, 20, 20, 20 + n)).ToArray();

        var row = Assert.Single(SectorComparison.Build([Driver("Bart", true, laps)]));

        Assert.Equal([8, 7, 6, 5, 4], row.Last.Select(l => l.Number));
    }

    [Fact]
    public void Best_shades_mark_the_session_best_sector()
    {
        var rows = SectorComparison.Build(
        [
            Driver("Bart", true, Lap(2, 61.9, 23.3, 18.6, 20.0)),
            Driver("Frison", false, Lap(2, 60.6, 22.5, 18.1, 20.0)),
        ]);

        Assert.Equal((SectorShade.PersonalBest, SectorShade.PersonalBest, SectorShade.SessionBest), rows[0].BestShades);
        Assert.Equal((SectorShade.SessionBest, SectorShade.SessionBest, SectorShade.SessionBest), rows[1].BestShades);
    }

    [Fact]
    public void Defaults_are_player_fastest_and_the_cars_around_the_player()
    {
        DriverState Car(string key, int position, double best, bool player = false)
            => new() { Key = key, Name = key, Position = position, BestLap = best, IsPlayer = player };
        StandingsRow Row(DriverState d) => new(d, SectorTimes.Empty, SectorTimes.Empty, SectorTimes.Empty,
            (SectorShade.None, SectorShade.None, SectorShade.None), null, 0, []);
        var view = new StandingsView(new SessionKey("Bart", 1, "AC", "Monza", "Mazda", "Race"),
        [
            Row(Car("P1", 1, 61.0)), Row(Car("P2", 2, 60.4)), Row(Car("P3", 3, 61.5)),
            Row(Car("Bart", 4, 61.9, player: true)), Row(Car("P5", 5, 62.0)), Row(Car("P6", 6, 62.2)),
        ], SectorTimes.Empty, 60.4);

        Assert.Equal(["Bart", "P2", "P3", "P5"], SectorComparison.DefaultKeys(view));
    }
}
