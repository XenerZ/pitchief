using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Core.Radio;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Radio;

namespace PitChief.Tests.Radio;

public sealed class EngineerTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private readonly Engineer _engineer = new();
    private double _t;

    private sealed record Car(
        double? FuelLaps = 10, int Laps = 0, int? Position = 5, double? Best = null, RaceFlag Flag = RaceFlag.None,
        SessionKind Kind = SessionKind.Race, int? TotalLaps = 20, bool PitLane = false, double? Ahead = -1.5, double? Behind = 2.0);

    /// <summary>One update <paramref name="dt"/> seconds after the previous one; returns the phrase ids said.</summary>
    private List<RadioCall> Step(Car car, double dt = 1)
    {
        _t += dt;
        var info = new SessionInfo { Game = "AssettoCorsa", TrackId = "monza", Kind = car.Kind, TotalLaps = car.TotalLaps, Flag = car.Flag };
        var player = new PlayerTelemetry { CompletedLaps = car.Laps, Position = car.Position, BestLapTime = car.Best, InPitLane = car.PitLane };
        var state = new RaceState(null, new FuelEstimate(null, null, car.FuelLaps, null, 1), At, null, true) { Info = info, Player = player };
        List<StandingsRow> rows = [];
        if (car.Ahead is { } a) rows.Add(Row("ahead", a));
        if (car.Behind is { } b) rows.Add(Row("behind", b));
        rows.Add(Row("far", -90)); // a car further up the road, never the nearest one
        return [.. _engineer.Update(state, new StandingsView(null, rows, SectorTimes.Empty, null), At.AddSeconds(_t))];
    }

    private static StandingsRow Row(string key, double gap)
        => new(new DriverState { Key = key, Name = key }, SectorTimes.Empty, SectorTimes.Empty, SectorTimes.Empty, default, null, 0, [])
        {
            GapToPlayer = gap,
        };

    private static List<string> Ids(IEnumerable<RadioCall> calls) => [.. calls.Select(c => ((Phrase)c.Parts[0]).Id)];

    [Fact]
    public void Fuel_warnings_once_per_stint_at_four_two_and_one()
    {
        Step(new Car(FuelLaps: 6));
        var four = Step(new Car(FuelLaps: 3.9));
        Assert.Empty(Step(new Car(FuelLaps: 3.5)));
        var two = Step(new Car(FuelLaps: 1.9));
        var one = Step(new Car(FuelLaps: 0.8));
        Assert.Empty(Step(new Car(FuelLaps: 0.5)));

        Assert.Equal([PhraseIds.EngFuel4], Ids(four));
        Assert.Equal(RadioPriority.Normal, four[0].Priority);
        Assert.Equal([PhraseIds.EngFuel2], Ids(two));
        Assert.Equal(RadioPriority.Urgent, two[0].Priority);
        Assert.Equal([PhraseIds.EngFuel1], Ids(one));
    }

    [Fact]
    public void Only_the_lowest_threshold_is_said_when_several_are_crossed()
    {
        Step(new Car(FuelLaps: 8));

        Assert.Equal([PhraseIds.EngFuel1], Ids(Step(new Car(FuelLaps: 0.9))));
    }

    [Fact]
    public void Refuelling_starts_a_new_stint()
    {
        Step(new Car(FuelLaps: 6));
        Step(new Car(FuelLaps: 3.9));
        Step(new Car(FuelLaps: 30, PitLane: true));

        Assert.Equal([PhraseIds.EngFuel4], Ids(Step(new Car(FuelLaps: 3.8))));
    }

    [Fact]
    public void Gradual_refuelling_starts_a_new_stint()
    {
        // Final review: games add fuel a little at a time during the stop.
        Step(new Car(FuelLaps: 6));
        Step(new Car(FuelLaps: 3.9));
        for (var laps = 3.9; laps < 20; laps += 0.05) Step(new Car(FuelLaps: laps, PitLane: true), dt: 0.1);
        Step(new Car(FuelLaps: 6));

        Assert.Equal([PhraseIds.EngFuel4], Ids(Step(new Car(FuelLaps: 3.8))));
    }

    [Fact]
    public void A_new_fuel_average_does_not_repeat_the_warning()
    {
        // The estimate may rise a little after an economical lap; that is not a refuel.
        Step(new Car(FuelLaps: 6));
        Step(new Car(FuelLaps: 3.9));
        Step(new Car(FuelLaps: 4.5));

        Assert.Empty(Step(new Car(FuelLaps: 3.7)));
    }

    [Fact]
    public void Gaps_every_second_lap_or_on_half_a_second_change()
    {
        Step(new Car(Laps: 0));
        var lap1 = Step(new Car(Laps: 1));
        var lap2 = Step(new Car(Laps: 2, Ahead: -1.7));
        var lap3 = Step(new Car(Laps: 3, Ahead: -1.6));
        var lap4 = Step(new Car(Laps: 4, Ahead: -2.3, Behind: 2.1));

        Assert.Equal([PhraseIds.EngGapAhead, PhraseIds.EngGapBehind], Ids(lap1));
        Assert.Equal(new Seconds(1.5), lap1[0].Parts[1]);
        Assert.Empty(lap2);
        Assert.Equal([PhraseIds.EngGapAhead, PhraseIds.EngGapBehind], Ids(lap3));
        Assert.Equal([PhraseIds.EngGapAhead], Ids(lap4));
        Assert.Equal(new Seconds(2.3), lap4[0].Parts[1]);
    }

    [Fact]
    public void Gaps_over_a_minute_are_not_said()
    {
        Step(new Car(Laps: 0, Ahead: -75, Behind: null));

        Assert.Empty(Step(new Car(Laps: 1, Ahead: -75, Behind: null)));
    }

    [Fact]
    public void Position_change_waits_three_seconds()
    {
        Assert.Empty(Step(new Car(Position: 5)));
        Assert.Empty(Step(new Car(Position: 4)));
        Assert.Empty(Step(new Car(Position: 4), dt: 1.5));
        var said = Step(new Car(Position: 4), dt: 1.6);
        Assert.Empty(Step(new Car(Position: 4)));
        Step(new Car(Position: 3));
        Assert.Empty(Step(new Car(Position: 4), dt: 3.5));

        Assert.Single(said);
        Assert.Equal(new Ordinal(4), said[0].Parts.Single());
    }

    [Fact]
    public void New_best_lap_says_its_time()
    {
        Assert.Empty(Step(new Car(Best: 63.2)));
        var better = Step(new Car(Best: 62.4));
        Assert.Empty(Step(new Car(Best: 62.4)));

        Assert.Equal([PhraseIds.EngBestLap], Ids(better));
        Assert.Equal(new LapTime(62.4), better[0].Parts[1]);
    }

    [Fact]
    public void Last_lap_of_a_lap_race_once()
    {
        Step(new Car(Laps: 18, Ahead: null, Behind: null));
        var last = Step(new Car(Laps: 19, Ahead: null, Behind: null));
        Assert.Empty(Step(new Car(Laps: 19, Ahead: null, Behind: null)));

        Assert.Contains(PhraseIds.EngLastLap, Ids(last));
    }

    [Fact]
    public void Green_once_and_flags_on_change()
    {
        Assert.Empty(Step(new Car(Flag: RaceFlag.None)));
        var green = Step(new Car(Flag: RaceFlag.Green));
        var yellow = Step(new Car(Flag: RaceFlag.Yellow));
        Assert.Empty(Step(new Car(Flag: RaceFlag.Yellow)));
        Assert.Empty(Step(new Car(Flag: RaceFlag.Green)));
        var blue = Step(new Car(Flag: RaceFlag.Blue));
        var black = Step(new Car(Flag: RaceFlag.Black));
        var finish = Step(new Car(Flag: RaceFlag.Chequered));

        Assert.Equal([PhraseIds.EngGreen], Ids(green));
        Assert.Equal(RadioPriority.Urgent, green[0].Priority);
        Assert.Equal([PhraseIds.EngYellow], Ids(yellow));
        Assert.Equal([PhraseIds.EngBlue], Ids(blue));
        Assert.Equal([PhraseIds.EngBlack], Ids(black));
        Assert.Equal([PhraseIds.EngChequered], Ids(finish));
    }

    [Fact]
    public void No_gaps_or_positions_outside_a_race()
    {
        Step(new Car(Kind: SessionKind.Practice, Laps: 0, Position: 5));
        Step(new Car(Kind: SessionKind.Practice, Laps: 1, Position: 2));

        Assert.Empty(Step(new Car(Kind: SessionKind.Practice, Laps: 2, Position: 2, Flag: RaceFlag.Green), dt: 4));
    }

    [Fact]
    public void In_the_pit_lane_only_fuel_is_said()
    {
        Step(new Car(Laps: 0, FuelLaps: 6, PitLane: true));

        Assert.Equal([PhraseIds.EngFuel4], Ids(Step(new Car(Laps: 1, FuelLaps: 3.9, PitLane: true, Flag: RaceFlag.Yellow))));
    }
}
