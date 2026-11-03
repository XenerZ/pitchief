using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Telemetry;

public class LapRecorderTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const double Length = 5800;
    private static readonly SessionKey Session = new("Bartek", 1000, "Assetto Corsa", "monza", "ferrari", "Practice");

    private static PlayerTelemetry F(
        int lap, double distance, double time, double? prevTime = null, bool pit = false, bool? isValid = null) =>
        new()
        {
            CurrentLap = lap,
            LapDistance = distance,
            CurrentLapTime = time,
            LastLapTime = prevTime,
            LapValid = isValid,
            InPitLane = pit,
            SpeedMs = 50,
            Throttle = 1,
            Brake = 0,
            Gear = 4,
            X = distance,
            Z = 0,
        };

    private static LapRecorder NewRecorder(double? length = Length) => new(() => length);

    /// <summary>Feeds the frames of one lap (from <paramref name="from"/> to just before the line) and returns any emitted lap.</summary>
    private static RecordedLap? Drive(
        LapRecorder recorder, int lap, double from = 0, double step = 10, double lapTime = 90, SessionKey? session = null,
        Func<double, bool?>? isValid = null, double to = Length)
    {
        RecordedLap? emitted = null;
        for (var d = from; d < to; d += step)
        {
            var lapOut = recorder.OnSample(session ?? Session, F(lap, d, d / Length * lapTime, isValid: isValid?.Invoke(d)));
            emitted ??= lapOut;
        }

        return emitted;
    }

    [Fact]
    public void Recorder_emits_lap_when_CurrentLap_increments()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        var partial = Drive(rec, 2); // the partial first lap is emitted, flagged as partial (not pit)
        Assert.True(partial?.Partial);
        Assert.False(partial!.Pit);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 91.234));

        Assert.NotNull(lap);
        Assert.Equal(2, lap.Number);
        Assert.Equal(91.234, lap.LapTimeSeconds);
        Assert.True(lap.Valid);   // no validity data during the lap: valid (SimHub has no "previous lap valid")
        Assert.Equal(Session, lap.Session);
        Assert.Equal(Length, lap.TrackLength);
        Assert.Equal(RecordedLap.PointCount, lap.Points.Count);
        Assert.True(lap.Coverage >= 0.95);
        Assert.False(lap.Pit);

        Assert.Null(rec.OnSample(Session, F(3, 40, 0.5)));
    }

    [Fact]
    public void Discarded_laps_report_why()
    {
        var reasons = new List<string>();
        var rec = new LapRecorder(() => Length, reasons.Add);

        Drive(rec, 1, from: 1000);
        Drive(rec, 3); // lap number jumped: the lap in progress is dropped
        Drive(rec, 4, from: 5000); // only the last stretch of lap 4 seen...
        rec.OnSample(Session, F(5, 2, 0.1, prevTime: 90)); // ...so lap 4 covers too little
        rec.OnSample(Session with { SessionType = "Qualify" }, F(5, 50, 1)); // session changed mid-lap

        Assert.Collection(reasons,
            r => Assert.Contains("lap number jumped from 1 to 3", r),
            r => Assert.StartsWith("lap 4: coverage", r),
            r => Assert.Contains("session changed", r));
    }

    [Fact]
    public void Recorder_uses_valid_flag_of_previous_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Recorder_falls_back_to_last_CurrentLapTime()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnSample(Session, F(2, 5790, 89.9));

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: null));

        Assert.NotNull(lap);
        Assert.Equal(89.9, lap.LapTimeSeconds);
    }

    [Fact]
    public void Wrapped_distance_at_the_line_stays_in_its_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnSample(Session, F(2, 5795, 89.9));
        rec.OnSample(Session, F(2, 3, 90.0)); // game wrapped the distance before CurrentLap changed

        var lap = rec.OnSample(Session, F(3, 8, 0.1, prevTime: 90.0));

        Assert.NotNull(lap);
        Assert.True(lap.Points[0].Time < 1, $"start of lap pulled from the end: {lap.Points[0].Time}");
        Assert.True(lap.Points[^1].Time > 85);

        // The wrapped sample leads the next lap instead.
        var next = Drive(rec, 3, from: 20);
        rec.OnSample(Session, F(3, 5795, 89.9));
        var lap3 = rec.OnSample(Session, F(4, 8, 0.1, prevTime: 90));
        Assert.Null(next);
        Assert.NotNull(lap3);
        Assert.True(lap3.Points[0].Time < 1);
        Assert.True(lap3.Coverage > 0.95);
    }

    [Fact]
    public void First_lap_after_reset_is_marked_partial_and_not_valid()
    {
        var rec = NewRecorder();
        Drive(rec, 7, from: 1000);

        var first = rec.OnSample(Session, F(8, 2, 0.1, prevTime: 95));
        Drive(rec, 8);
        var second = rec.OnSample(Session, F(9, 2, 0.1, prevTime: 90));

        Assert.NotNull(first);
        Assert.True(first.Partial);
        Assert.False(first.Pit);
        Assert.False(first.Valid);
        Assert.NotNull(second);
        Assert.False(second.Pit);
        Assert.False(second.Partial);
        Assert.True(second.Valid);

        rec.Reset();
        Drive(rec, 20);
        var afterReset = rec.OnSample(Session, F(21, 2, 0.1, prevTime: 90));
        Assert.NotNull(afterReset);
        Assert.True(afterReset.Partial);
        Assert.False(afterReset.Pit);
        Assert.False(afterReset.Valid);
    }

    [Fact]
    public void Any_pitlane_sample_marks_lap_pit()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        // overwrite none: add a pit sample in lap 2 near the end
        rec.OnSample(Session, F(2, 5790, 89.5, pit: true));

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Pit);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    public void Jump_by_more_than_one_or_backwards_discards_lap(int newLap)
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 3);

        Assert.Null(rec.OnSample(Session, F(newLap, 0, 0, prevTime: 90)));

        // State was zeroed: the lap that follows is a partial first lap again.
        Drive(rec, newLap, from: 20);
        var lap = rec.OnSample(Session, F(newLap + 1, 2, 0.1, prevTime: 90));
        Assert.NotNull(lap);
        Assert.Equal(newLap, lap.Number);
        Assert.True(lap.Partial);
        Assert.False(lap.Pit);
        Assert.False(lap.Valid);
    }


    [Fact]
    public void Session_change_discards_current_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        var other = Session with { SessionStartUnix = 2000 };

        Assert.Null(rec.OnSample(other, F(3, 2, 0.1, prevTime: 90)));

        // The lap that follows is a partial first lap again.
        Drive(rec, 3, from: 20, session: other);
        var lap = rec.OnSample(other, F(4, 2, 0.1, prevTime: 90));
        Assert.NotNull(lap);
        Assert.Equal(3, lap.Number);
        Assert.True(lap.Partial);
        Assert.False(lap.Pit);
        Assert.False(lap.Valid);
    }

    [Fact]
    public void Partial_lap_after_a_key_change_is_pit_only_with_pit_lane_data()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        var other = Session with { SessionStartUnix = 2000 };

        // Rejoined from the pits under the new key: the pit-lane sample, not the reset, makes it a pit lap.
        rec.OnSample(other, F(3, 10, 0.2, pit: true));
        Drive(rec, 3, from: 20, session: other);
        var lap = rec.OnSample(other, F(4, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Partial);
        Assert.True(lap.Pit);
    }

    [Theory]
    [InlineData("Practice")]
    [InlineData("Race")]
    public void NewSession_marker_swap_mid_lap_keeps_the_lap(string realType)
    {
        var real = Session with { SessionType = realType };
        var marker = Session with { SessionType = SessionKey.NewSessionSegment };
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000, session: marker);
        Drive(rec, 2, session: marker);
        // marker -> real mid-lap
        rec.OnSample(real, F(2, 5000, 80));
        Drive(rec, 3, from: 0, session: real);

        var lap = rec.OnSample(marker, F(4, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.Equal(3, lap.Number);
        Assert.False(lap.Pit);
    }

    [Fact]
    public void Valid_comes_from_CurrentLapIsValid_when_seen()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, isValid: _ => true);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90, isValid: true));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Lap_is_not_valid_when_CurrentLapIsValid_turns_false_mid_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, isValid: d => d < 3000);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90, isValid: true));

        Assert.NotNull(lap);
        Assert.False(lap.Valid);
    }

    [Fact]
    public void Clock_reset_a_packet_before_the_lap_number_keeps_the_lap()
    {
        // Review 2 I1: SimHub (AC and LMU) resets the lap clock and distance one packet before CurrentLap changes.
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        Assert.Null(rec.OnSample(Session, F(2, 2, 0.05, prevTime: 89.95)));   // the line, still "lap 2"

        var lap = rec.OnSample(Session, F(3, 6, 0.1, prevTime: 89.95));

        Assert.NotNull(lap);
        Assert.Equal(2, lap.Number);
        Assert.Equal(89.95, lap.LapTimeSeconds, 3);
    }

    [Fact]
    public void A_lap_invalidated_once_stays_invalid()
    {
        // Review 2 I3: the game may report the lap valid again later in the lap.
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, isValid: d => d is < 2000 or > 2500);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90, isValid: true));

        Assert.False(lap!.Valid);
    }

    [Fact]
    public void A_simhub_outage_of_a_few_seconds_keeps_the_lap_from_analysis()
    {
        // Review 2 I2: 15 s without data on a 147 s lap is a 10% hole - small in distance, but the trace across it is a
        // straight line, so the lap must not be analysed or become a reference.
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        for (var d = 0.0; d < Length; d += 10)
            if (d is < 2000 or > 2580) rec.OnSample(Session, F(2, d, d / Length * 147));

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 147));

        Assert.NotNull(lap);
        Assert.True(lap.Coverage < PitChief.Telemetry.Live.TelemetryService.AnalysisCoverage, $"coverage {lap.Coverage:P0}");
    }

    [Fact]
    public void Lap_carries_its_sectors_when_they_add_up()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 89.95) with { LastSectors = new SectorTimes(30, 30, 29.95) });

        Assert.Equal(new SectorTimes(30, 30, 29.95), lap!.Sectors);
    }

    [Fact]
    public void Stale_sectors_of_the_lap_before_are_dropped()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90) with { LastSectors = new SectorTimes(30, 30, 28) });

        Assert.Equal(SectorTimes.Empty, lap!.Sectors);
    }

    [Fact]
    public async Task Ac_recording_laps_have_sectors()
    {
        var (laps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac);

        var lap = laps.Single(l => Math.Abs(l.LapTimeSeconds - 62.441) < 0.001);
        Assert.Equal(new SectorTimes(23.607, 18.897, 19.937), lap.Sectors);
    }

    [Fact]
    public void Stale_last_lap_time_at_the_line_falls_back_to_the_lap_clock()
    {
        // SimHub switches CurrentLap a packet before LastLapTime: the boundary still reports the lap before.
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnSample(Session, F(3, 2, 0.1, prevTime: 88));      // lap 2 finished: 88 s
        for (var d = 10.0; d < Length; d += 10) rec.OnSample(Session, F(3, d, d / Length * 90, prevTime: 88));

        var lap = rec.OnSample(Session, F(4, 2, 0.1, prevTime: 88));   // still lap 2's time

        Assert.NotNull(lap);
        Assert.InRange(lap.LapTimeSeconds, 89.8, 90.0);
    }

    [Fact]
    public void Valid_defaults_to_true_when_both_flags_missing()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Late_samples_at_the_end_of_the_track_right_after_CurrentLap_change_are_dropped()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));
        // game changed CurrentLap first; distance has not wrapped yet
        rec.OnSample(Session, F(3, 5799, 0.2));
        Drive(rec, 3, from: 10);

        var lap = rec.OnSample(Session, F(4, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Points[^1].Time > 85, $"end of lap polluted: {lap.Points[^1].Time}");
        Assert.True(lap.Points[0].Time < 1);
    }

    [Fact]
    public void Lap_time_going_backwards_within_a_lap_restarts_as_first_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnSample(Session, F(2, 5790, 89.5));
        rec.OnSample(Session, F(2, 1000, 2.0)); // restart/teleport in the same lap number
        Drive(rec, 2, from: 1020);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Partial);
        Assert.False(lap.Pit);
        Assert.False(lap.Valid);
        Assert.True(lap.Coverage < 0.95); // the earlier samples were discarded
    }

    [Fact]
    public void Coverage_below_50_percent_is_discarded()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, to: 2500);   // the data stops at 43% of the lap

        Assert.Null(rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90)));
        // recorder keeps working afterwards
        Drive(rec, 3);
        Assert.NotNull(rec.OnSample(Session, F(4, 2, 0.1, prevTime: 90)));
    }

    [Fact]
    public void Track_length_defaults_to_maximum_lap_distance()
    {
        var rec = NewRecorder(length: null);
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.Equal(5790, lap.TrackLength);
    }

    [Fact]
    public async Task Ac_recording_gives_full_laps_with_the_game_times()
    {
        var (laps, events) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac);

        Assert.True(events > 0);
        foreach (var l in laps)
            output.WriteLine($"lap #{l.Number} {l.LapTimeSeconds:F3}s cov={l.Coverage:F3} len={l.TrackLength:F1} pit={l.Pit} valid={l.Valid}");
        var good = laps.Where(l => l.Coverage >= 0.85 && !l.Partial).ToList();

        // Step 0: laps 2 and 3 of the AC run (CrewChief logged 1:13.662 for lap 3), Monza 66 junior = 2395.6 m.
        Assert.Equal([62.441, 73.662], good.Select(l => Math.Round(l.LapTimeSeconds, 3)));
        Assert.All(good, l => Assert.Equal(2395.6, l.TrackLength, 1));
        Assert.All(good, l => Assert.Equal(RecordedLap.PointCount, l.Points.Count));
    }

    [Fact]
    public async Task Lmu_recording_gives_its_full_lap()
    {
        var (laps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Lmu);

        var lap = Assert.Single(laps, l => l.Coverage >= 0.85 && !l.Partial);
        Assert.Equal(2, lap.Number);
        Assert.Equal(147.852, lap.LapTimeSeconds, 3);   // 2:27.852 (step 0)
        Assert.Equal(5497.4, lap.TrackLength, 1);
    }

    [Fact]
    public void Source_dropping_mid_lap_leaves_the_lap_too_thin_to_analyse()
    {
        // SimHub closed for 40% of a lap: the lap is emitted at the line but below the analysis coverage.
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        for (var d = 0.0; d < Length; d += 10)
            if (d is < 1500 or > 3820) rec.OnSample(Session, F(2, d, d / Length * 90));

        var lap = rec.OnSample(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Coverage < PitChief.Telemetry.Live.TelemetryService.AnalysisCoverage, $"coverage {lap.Coverage:P0}");
    }

    [Fact]
    public void Restart_does_not_glue_two_sessions()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, to: 3000);
        var restarted = Session with { SessionStartUnix = Session.SessionStartUnix + 60 };

        Drive(rec, 1, session: restarted);   // the game restarted: lap 1 again, new session
        var lap = rec.OnSample(restarted, F(2, 2, 0.1, prevTime: 90));

        Assert.True(lap is null || lap.Partial);
    }

}
