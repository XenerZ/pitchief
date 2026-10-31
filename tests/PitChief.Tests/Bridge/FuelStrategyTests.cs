using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;

namespace PitChief.Tests.Bridge;

public sealed class FuelStrategyTests
{
    private static TelemetryFrame Frame(
        int? lap,
        double? fuel,
        bool? inPit = false,
        int? sessionLaps = null,
        int? completed = null,
        double? timeRemaining = null,
        double? lapTimePrevious = null) =>
        new()
        {
            CurrentLap = lap,
            FuelLeft = fuel,
            InPitlane = inPit,
            SessionNumberOfLaps = sessionLaps,
            CompletedLaps = completed,
            SessionTimeRemaining = timeRemaining,
            LapTimePrevious = lapTimePrevious,
        };

    /// <summary>Feeds one frame per lap start: lap 1 at fuels[0], lap 2 at fuels[1], ... Returns the last frame.</summary>
    private static TelemetryFrame FeedLapStarts(FuelStrategy strategy, params double[] fuels)
    {
        TelemetryFrame? last = null;
        for (var i = 0; i < fuels.Length; i++)
        {
            last = Frame(i + 1, fuels[i]);
            strategy.OnFrame(last);
        }

        return last!;
    }

    [Fact]
    public void Average_excludes_first_lap_pit_laps_and_refuels()
    {
        var strategy = new FuelStrategy();

        strategy.OnFrame(Frame(1, 100));            // observation starts in lap 1
        strategy.OnFrame(Frame(2, 97));             // lap 1 (3.0) is the first lap: skipped
        strategy.OnFrame(Frame(2, 96, inPit: true)); // lap 2 touches the pit lane
        strategy.OnFrame(Frame(3, 90));             // lap 2 (7.0) has a pit sample: skipped
        strategy.OnFrame(Frame(4, 87));             // lap 3: 90 -> 87 = 3.0 counted
        strategy.OnFrame(Frame(5, 100));            // lap 4: 87 -> 100 = refuel, skipped
        strategy.OnFrame(Frame(6, 98));             // lap 5: 100 -> 98 = 2.0 counted
        var current = Frame(7, 98);                 // lap 6: 98 -> 98 = 0 (paused), skipped
        strategy.OnFrame(current);

        var estimate = strategy.Estimate(current);

        Assert.Equal(2, estimate.SampleLaps);
        Assert.Equal(2.5, estimate.AveragePerLap!.Value, 6);
        Assert.Equal(98 / 2.5, estimate.LapsOfFuel!.Value, 6);
        Assert.Equal(98, estimate.FuelLeft);
    }

    [Fact]
    public void Average_uses_last_5_counted_laps()
    {
        var strategy = new FuelStrategy();

        // Lap 1 skipped; laps 2..8 consume 1,2,3,4,5,6,7 litres.
        var current = FeedLapStarts(strategy, 100, 100, 99, 97, 94, 90, 85, 79, 72);

        var estimate = strategy.Estimate(current);

        Assert.Equal(5, estimate.SampleLaps);
        Assert.Equal(5.0, estimate.AveragePerLap!.Value, 6); // (3+4+5+6+7) / 5
    }

    [Fact]
    public void Fuel_to_finish_for_lap_race()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 30, 30, 27.5, 25, 22.5);
        var current = Frame(6, 20, sessionLaps: 12, completed: 2); // 10 laps to go
        strategy.OnFrame(current);

        var estimate = strategy.Estimate(current);

        Assert.Equal(2.5, estimate.AveragePerLap!.Value, 6);
        Assert.Equal(6.25, estimate.FuelToFinish!.Value, 6); // (10 + 0.5) * 2.5 - 20
    }

    [Fact]
    public void Fuel_to_finish_for_timed_race()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 19, 19, 16, 13);
        var current = Frame(5, 10, timeRemaining: 600, lapTimePrevious: 100); // ceil(600/100) + 1 = 7 laps
        strategy.OnFrame(current);

        var estimate = strategy.Estimate(current);

        Assert.Equal(3.0, estimate.AveragePerLap!.Value, 6);
        Assert.Equal(12.5, estimate.FuelToFinish!.Value, 6); // (7 + 0.5) * 3 - 10
    }

    [Fact]
    public void Fuel_to_finish_is_null_but_other_fields_stay_when_race_length_is_unknown()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 19, 19, 16, 13);
        var current = Frame(5, 10, timeRemaining: 600, lapTimePrevious: null);
        strategy.OnFrame(current);

        var estimate = strategy.Estimate(current);

        Assert.Null(estimate.FuelToFinish);
        Assert.Equal(3.0, estimate.AveragePerLap!.Value, 6);
        Assert.Equal(10 / 3.0, estimate.LapsOfFuel!.Value, 6);
        Assert.Equal(10, estimate.FuelLeft);
    }

    [Fact]
    public void Fuel_to_finish_is_never_negative()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 100, 100, 97.5, 95);
        var current = Frame(5, 92.5, sessionLaps: 10, completed: 7); // 3 laps to go, tank nearly full
        strategy.OnFrame(current);

        var estimate = strategy.Estimate(current);

        Assert.Equal(0, estimate.FuelToFinish);
    }

    [Fact]
    public void No_estimate_before_any_lap_is_counted()
    {
        var strategy = new FuelStrategy();
        var current = FeedLapStarts(strategy, 50, 48);

        var estimate = strategy.Estimate(current);

        Assert.Equal(new FuelEstimate(48, null, null, null, 0), estimate);
    }

    [Fact]
    public void No_data_when_game_reports_no_fuel()
    {
        var strategy = new FuelStrategy();
        TelemetryFrame? last = null;
        for (var lap = 1; lap <= 6; lap++)
        {
            last = Frame(lap, null, sessionLaps: 10, completed: lap - 1);
            strategy.OnFrame(last);
        }

        var estimate = strategy.Estimate(last!);

        Assert.Equal(new FuelEstimate(null, null, null, null, 0), estimate);
    }

    [Fact]
    public void Estimate_is_empty_when_current_frame_has_no_fuel_even_with_samples()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 30, 30, 27.5, 25);

        var estimate = strategy.Estimate(Frame(5, null));

        Assert.Equal(new FuelEstimate(null, null, null, null, 0), estimate);
    }

    [Fact]
    public void Frames_without_lap_or_fuel_do_not_disturb_the_bookkeeping()
    {
        var strategy = new FuelStrategy();
        strategy.OnFrame(Frame(1, 30));
        strategy.OnFrame(Frame(null, 29));  // no lap: ignored
        strategy.OnFrame(Frame(2, 30));     // lap 1 skipped
        strategy.OnFrame(Frame(2, null, inPit: true)); // no fuel: ignored, so no pit flag either
        strategy.OnFrame(Frame(3, 27.5));   // lap 2: 2.5 counted
        var current = Frame(4, 25);
        strategy.OnFrame(current);          // lap 3: 2.5 counted

        var estimate = strategy.Estimate(current);

        Assert.Equal(2, estimate.SampleLaps);
        Assert.Equal(2.5, estimate.AveragePerLap!.Value, 6);
    }

    [Fact]
    public void Reset_forgets_samples_and_skips_the_next_first_lap_again()
    {
        var strategy = new FuelStrategy();
        FeedLapStarts(strategy, 30, 30, 27.5, 25);

        strategy.Reset();
        var current = FeedLapStarts(strategy, 50, 40, 38); // lap 1 (10) skipped as the first lap, lap 2: 2.0 counted

        var estimate = strategy.Estimate(current);

        Assert.Equal(1, estimate.SampleLaps);
        Assert.Equal(2.0, estimate.AveragePerLap!.Value, 6);
    }

    [Fact]
    public void Constructor_rejects_invalid_arguments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FuelStrategy(reserveLaps: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FuelStrategy(averageOverLaps: 0));
    }
}
