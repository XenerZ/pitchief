using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Telemetry;

public class LapRecorderTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const double Length = 5800;
    private static readonly SessionKey Session = new("Bartek", 1000, "Assetto Corsa", "monza", "ferrari", "Practice");

    private static TelemetryFrame F(
        int lap, double distance, double time, double? prevTime = null, bool? prevValid = null, bool pit = false, bool? isValid = null) =>
        new()
        {
            CurrentLap = lap,
            DistanceRoundTrack = distance,
            CurrentLapTime = time,
            LapTimePrevious = prevTime,
            PreviousLapWasValid = prevValid,
            CurrentLapIsValid = isValid,
            InPitlane = pit,
            SpeedMs = 50,
            Throttle = 1,
            Brake = 0,
            Gear = 4,
            SteeringAngle = 0,
            WorldPosition_x = distance,
            WorldPosition_z = 0,
        };

    private static LapRecorder NewRecorder(double? length = Length) => new(() => length);

    /// <summary>Feeds the frames of one lap (from <paramref name="from"/> to just before the line) and returns any emitted lap.</summary>
    private static RecordedLap? Drive(
        LapRecorder recorder, int lap, double from = 0, double step = 10, double lapTime = 90, SessionKey? session = null,
        Func<double, bool?>? isValid = null)
    {
        RecordedLap? emitted = null;
        for (var d = from; d < Length; d += step)
        {
            var lapOut = recorder.OnFrame(session ?? Session, F(lap, d, d / Length * lapTime, isValid: isValid?.Invoke(d)));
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

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 91.234, prevValid: false));

        Assert.NotNull(lap);
        Assert.Equal(2, lap.Number);
        Assert.Equal(91.234, lap.LapTimeSeconds);
        Assert.False(lap.Valid);
        Assert.Equal(Session, lap.Session);
        Assert.Equal(Length, lap.TrackLength);
        Assert.Equal(RecordedLap.PointCount, lap.Points.Count);
        Assert.True(lap.Coverage >= 0.95);
        Assert.False(lap.Pit);

        Assert.Null(rec.OnFrame(Session, F(3, 40, 0.5)));
    }

    [Fact]
    public void Discarded_laps_report_why()
    {
        var reasons = new List<string>();
        var rec = new LapRecorder(() => Length, reasons.Add);

        Drive(rec, 1, from: 1000);
        Drive(rec, 3); // lap number jumped: the lap in progress is dropped
        Drive(rec, 4, from: 5000); // only the last stretch of lap 4 seen...
        rec.OnFrame(Session, F(5, 2, 0.1, prevTime: 90)); // ...so lap 4 covers too little
        rec.OnFrame(Session with { SessionType = "Qualify" }, F(5, 50, 1)); // session changed mid-lap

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

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Recorder_falls_back_to_last_CurrentLapTime()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnFrame(Session, F(2, 5790, 89.9));

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: null));

        Assert.NotNull(lap);
        Assert.Equal(89.9, lap.LapTimeSeconds);
    }

    [Fact]
    public void Wrapped_distance_at_the_line_stays_in_its_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnFrame(Session, F(2, 5795, 89.9));
        rec.OnFrame(Session, F(2, 3, 90.0)); // game wrapped the distance before CurrentLap changed

        var lap = rec.OnFrame(Session, F(3, 8, 0.1, prevTime: 90.0, prevValid: true));

        Assert.NotNull(lap);
        Assert.True(lap.Points[0].Time < 1, $"start of lap pulled from the end: {lap.Points[0].Time}");
        Assert.True(lap.Points[^1].Time > 85);

        // The wrapped sample leads the next lap instead.
        var next = Drive(rec, 3, from: 20);
        rec.OnFrame(Session, F(3, 5795, 89.9));
        var lap3 = rec.OnFrame(Session, F(4, 8, 0.1, prevTime: 90, prevValid: true));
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

        var first = rec.OnFrame(Session, F(8, 2, 0.1, prevTime: 95, prevValid: true));
        Drive(rec, 8);
        var second = rec.OnFrame(Session, F(9, 2, 0.1, prevTime: 90, prevValid: true));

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
        var afterReset = rec.OnFrame(Session, F(21, 2, 0.1, prevTime: 90, prevValid: true));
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
        rec.OnFrame(Session, F(2, 5790, 89.5, pit: true));

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true));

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

        Assert.Null(rec.OnFrame(Session, F(newLap, 0, 0, prevTime: 90, prevValid: true)));

        // State was zeroed: the lap that follows is a partial first lap again.
        Drive(rec, newLap, from: 20);
        var lap = rec.OnFrame(Session, F(newLap + 1, 2, 0.1, prevTime: 90, prevValid: true));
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

        Assert.Null(rec.OnFrame(other, F(3, 2, 0.1, prevTime: 90, prevValid: true)));

        // The lap that follows is a partial first lap again.
        Drive(rec, 3, from: 20, session: other);
        var lap = rec.OnFrame(other, F(4, 2, 0.1, prevTime: 90, prevValid: true));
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
        rec.OnFrame(other, F(3, 10, 0.2, pit: true));
        Drive(rec, 3, from: 20, session: other);
        var lap = rec.OnFrame(other, F(4, 2, 0.1, prevTime: 90, prevValid: true));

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
        rec.OnFrame(real, F(2, 5000, 80));
        Drive(rec, 3, from: 0, session: real);

        var lap = rec.OnFrame(marker, F(4, 2, 0.1, prevTime: 90, prevValid: true));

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

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: false, isValid: true));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Lap_is_not_valid_when_CurrentLapIsValid_turns_false_mid_lap()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2, isValid: d => d < 3000);

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true, isValid: true));

        Assert.NotNull(lap);
        Assert.False(lap.Valid);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void PreviousLapWasValid_is_used_without_CurrentLapIsValid(bool previous, bool expected)
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: previous));

        Assert.NotNull(lap);
        Assert.Equal(expected, lap.Valid);
    }

    [Fact]
    public void Valid_defaults_to_true_when_both_flags_missing()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90));

        Assert.NotNull(lap);
        Assert.True(lap.Valid);
    }

    [Fact]
    public void Late_samples_at_the_end_of_the_track_right_after_CurrentLap_change_are_dropped()
    {
        var rec = NewRecorder();
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);
        rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true));
        // game changed CurrentLap first; distance has not wrapped yet
        rec.OnFrame(Session, F(3, 5799, 0.2));
        Drive(rec, 3, from: 10);

        var lap = rec.OnFrame(Session, F(4, 2, 0.1, prevTime: 90, prevValid: true));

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
        rec.OnFrame(Session, F(2, 5790, 89.5));
        rec.OnFrame(Session, F(2, 1000, 2.0)); // restart/teleport in the same lap number
        Drive(rec, 2, from: 1020);

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true));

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
        Drive(rec, 2, step: 40);

        Assert.Null(rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true)));
        // recorder keeps working afterwards
        Drive(rec, 3);
        Assert.NotNull(rec.OnFrame(Session, F(4, 2, 0.1, prevTime: 90, prevValid: true)));
    }

    [Fact]
    public void Track_length_defaults_to_maximum_lap_distance()
    {
        var rec = NewRecorder(length: null);
        Drive(rec, 1, from: 1000);
        Drive(rec, 2);

        var lap = rec.OnFrame(Session, F(3, 2, 0.1, prevTime: 90, prevValid: true));

        Assert.NotNull(lap);
        Assert.Equal(5790, lap.TrackLength);
    }

    [Fact]
    public async Task Real_recording_yields_three_laps_of_monza()
    {
        var (laps, events) = await MonzaRecording.ReplayAsync();

        Assert.True(events > 0);
        foreach (var l in laps)
            output.WriteLine($"lap #{l.Number} {l.LapTimeSeconds:F3}s cov={l.Coverage:F3} len={l.TrackLength:F1} pit={l.Pit} valid={l.Valid}");
        var good = laps.Where(l => l.Coverage >= 0.85).ToList();
        Assert.True(good.Count >= 2, $"laps: {string.Join(", ", laps.Select(l => $"#{l.Number} {l.LapTimeSeconds:F3}s cov={l.Coverage:F2} len={l.TrackLength:F0} pit={l.Pit} valid={l.Valid}"))}");
        Assert.All(good, l => Assert.InRange(l.TrackLength, 5700, 5900));
        Assert.All(good, l => Assert.Equal(RecordedLap.PointCount, l.Points.Count));
    }

}
