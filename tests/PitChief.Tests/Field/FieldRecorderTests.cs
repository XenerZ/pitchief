using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Field;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Field;

public sealed class FieldRecorderTests
{
    private const double Length = 3000;
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly SessionKey Key = new("Bart", 1000, "AC", "Monza", "GT3", "Race");
    private static readonly SessionInfo Session = new() { Game = "AC", TrackId = "Monza", TrackLength = Length };

    private readonly FieldRecorder _recorder = new(new SectorBoundaries());
    private double _t;

    /// <summary>A rival at <paramref name="distance"/> on <paramref name="lap"/> (the game's lap in progress), on the X axis at the same distance.</summary>
    private static DriverState Car(double distance, int lap, double? lastLap = null, bool pitLane = false, double? speed = 50, string key = "R")
        => new()
        {
            Key = key, Name = key, Lap = lap, LapDistance = distance, X = distance, Z = 0, SpeedMs = speed, LastLap = lastLap,
            InPitLane = pitLane,
        };

    private IReadOnlyList<FieldLap> At(double seconds, params DriverState[] drivers) => At(seconds, true, drivers);

    private IReadOnlyList<FieldLap> At(double seconds, bool fieldKnown, params DriverState[] drivers)
    {
        _t = seconds;
        var at = T0.AddSeconds(seconds);
        // The player drives on (their lap clock runs) unless the test froze them, as a game pause does.
        var clock = _playerFrozenAt ?? seconds;
        var player = new PlayerTelemetry { CurrentLapTime = clock, LapDistance = clock * 10 % Length };
        return _recorder.OnSnapshot(Key, new SimSnapshot(at, at, Session, player, drivers, fieldKnown));
    }

    private double? _playerFrozenAt;

    /// <summary>Drives the rival at 50 m/s, a sample every 0.2 s (10 m), from <paramref name="from"/> to <paramref name="to"/> metres of race distance.</summary>
    private List<FieldLap> Drive(double from, double to, Func<double, int, DriverState>? car = null, double startAt = 0)
    {
        var laps = new List<FieldLap>();
        for (var d = from; d <= to; d += 10)
        {
            var lap = (int)(d / Length) + 1;
            laps.AddRange(At(startAt + (d - from) / 50, (car ?? ((x, l) => Car(x, l)))(d % Length, lap)));
        }
        return laps;
    }

    [Fact]
    public void Lap_ends_when_the_lap_count_grows()
    {
        var laps = Drive(2900, 2 * Length + 100);

        var lap = Assert.Single(laps, l => !l.Flags.HasFlag(FieldLapFlags.Partial));
        Assert.Equal(2, lap.Number);
        Assert.Equal("R", lap.Driver.Key);
        Assert.Equal(60, lap.LapTimeSeconds!.Value, 2);
        Assert.Null(lap.Valid);
        Assert.Equal(Key, lap.Session);
        Assert.InRange(lap.Path.Count, 295, 305);
        Assert.All(lap.Path, p => Assert.InRange(p.Distance, 0, Length));
        Assert.InRange(lap.Path[0].Time, 0, 0.2);
        Assert.InRange(lap.Path[^1].Time, 59.7, 60);
    }

    [Fact]
    public void Fresh_last_lap_time_is_used_and_stale_one_is_not()
    {
        // Lap 2 (60 s by the clock) ends with the game's 60.123; lap 3 ends with the same, stale, 60.123 → the clock's time.
        var laps = Drive(2900, 3 * Length + 100, (x, l) => Car(x, l, lastLap: l switch { 3 => 60.123, 4 => 60.123, _ => 61.5 }));
        Assert.Equal(60.123, laps.Single(l => l.Number == 2).LapTimeSeconds!.Value, 3);
        Assert.Equal(60, laps.Single(l => l.Number == 3).LapTimeSeconds!.Value, 2);

        // A game time 1 s away from the clock's is not believed either.
        var far = new FieldRecorder(new SectorBoundaries());
        var at = T0;
        FieldLap? farLap = null;
        for (var d = 2900.0; d <= 2 * Length + 100; d += 10, at = at.AddSeconds(0.2))
        {
            var lap = (int)(d / Length) + 1;
            var car = Car(d % Length, lap, lastLap: lap == 3 ? 61.0 : 70);
            farLap ??= far.OnSnapshot(Key, new SimSnapshot(at, at, Session, null, [car])).FirstOrDefault(l => l.Number == 2);
        }
        Assert.Equal(60, farLap!.LapTimeSeconds!.Value, 2);
    }

    [Fact]
    public void Driver_joining_mid_lap_gives_a_partial_first_lap()
    {
        var laps = Drive(1500, 2 * Length + 100);

        Assert.Equal(new[] { 1, 2 }, laps.Select(l => l.Number));
        Assert.True(laps[0].Flags.HasFlag(FieldLapFlags.Partial));
        Assert.Equal(FieldLapFlags.None, laps[1].Flags);
    }

    [Fact]
    public void Driver_leaving_and_coming_back_does_not_glue_laps()
    {
        Drive(2900, Length + 1000);                     // lap 2 started at 60 s... up to 1000 m
        var gone = _t;
        At(gone + 6);                                   // 6 s without the rival (field known): its lap is dropped
        var back = Drive(Length + 1300, 2 * Length + 100, startAt: gone + 6.2);

        var lap = Assert.Single(back);
        Assert.Equal(2, lap.Number);
        Assert.True(lap.Flags.HasFlag(FieldLapFlags.Partial));
        Assert.All(lap.Path, p => Assert.True(p.Distance >= 1300));
    }

    [Fact]
    public void Pit_entry_and_exit_flag_in_and_out_laps()
    {
        // Pit lane from 2800 m on lap 2 to 200 m on lap 3 (the line is in the pit lane).
        bool Pit(double x, int l) => (l == 2 && x >= 2800) || (l == 3 && x <= 200);
        var laps = Drive(2900, 3 * Length + 100, (x, l) => Car(x, l, pitLane: Pit(x, l)));

        Assert.Equal(FieldLapFlags.InLap, laps.Single(l => l.Number == 2).Flags);
        Assert.Equal(FieldLapFlags.OutLap, laps.Single(l => l.Number == 3).Flags);
    }

    [Fact]
    public void Standing_in_the_pits_makes_no_lap()
    {
        Drive(2900, Length + 100);
        var laps = new List<FieldLap>();
        for (var i = 0; i < 600; i++) laps.AddRange(At(_t + 0.2, Car(1500, 2, pitLane: true, speed: 0)));

        Assert.Empty(laps);
    }

    [Fact]
    public void Unknown_field_changes_nothing()
    {
        Drive(2900, Length + 2900);
        var stop = _t;
        for (var i = 1; i <= 50; i++) Assert.Empty(At(stop + i * 0.2, fieldKnown: false));   // 10 s without a field
        var laps = Drive(Length + 2910, 2 * Length + 100, startAt: stop + 10.2);

        var lap = Assert.Single(laps);
        Assert.False(lap.Flags.HasFlag(FieldLapFlags.Partial));
        Assert.Equal(2, lap.Number);
    }

    [Fact]
    public void Game_pause_is_taken_out_of_rival_times()
    {
        // Paused at 1500 m of lap 2 for 13 s: the source keeps sending packets, the field does not move (LMU recording).
        Drive(2900, Length + 1500);
        var paused = _t;
        _playerFrozenAt = paused;
        for (var i = 1; i <= 65; i++) At(paused + i * 0.2, Car(1500, 2));
        _playerFrozenAt = null;
        var laps = Drive(Length + 1510, 2 * Length + 100, startAt: paused + 13.2);

        var lap = Assert.Single(laps);
        Assert.Equal(60, lap.LapTimeSeconds!.Value, 1);
        Assert.InRange(lap.Path[^1].Time, 59.5, 60);
    }

    [Fact]
    public void A_rival_standing_while_the_player_drives_is_not_a_pause()
    {
        // Review: the only rival on track stops for 30 s (the rest are in the garage): its lap really took 30 s longer.
        Drive(2900, Length + 1500);
        var stopped = _t;
        for (var i = 1; i <= 150; i++) At(stopped + i * 0.2, Car(1500, 2, speed: 0));
        var laps = Drive(Length + 1510, 2 * Length + 100, startAt: stopped + 30.2);

        Assert.Equal(90, Assert.Single(laps).LapTimeSeconds!.Value, 1);
    }

    [Fact]
    public void Going_back_across_the_line_is_not_a_lap()
    {
        // Review: "return to pits" from 1500 m to 50 m of the same lap (the count stays) is a jump, not the line.
        Drive(2900, Length + 1500);
        At(_t + 0.2, Car(50, 2));
        var laps = Drive(60, Length + 100, (x, l) => Car(x, l + 1), _t + 0.2);

        var lap = Assert.Single(laps);
        Assert.Equal(2, lap.Number);
        Assert.True(lap.Flags.HasFlag(FieldLapFlags.Partial));
        Assert.Null(lap.LapTimeSeconds);   // neither the game nor a whole line-to-line lap times it
    }

    [Fact]
    public void A_game_lap_time_one_packet_late_is_waited_for()
    {
        // Review: the game updates LastLap a packet after the count; the lap must not take the previous lap's time.
        // The game's last lap while lap l runs: lap 1 (partial) 60.3, lap 2 60.2, lap 3 60.4; the first packet of a lap still shows the one before.
        static double Shown(int l) => l switch { 2 => 60.3, 3 => 60.2, 4 => 60.4, _ => 70.0 };
        var laps = Drive(2900, 3 * Length + 100, (x, l) => Car(x, l, lastLap: Shown(x < 10 ? l - 1 : l)));

        Assert.Equal(60.2, laps.Single(l => l.Number == 2).LapTimeSeconds!.Value, 3);
        Assert.Equal(60.4, laps.Single(l => l.Number == 3).LapTimeSeconds!.Value, 3);
    }

    [Fact]
    public void Speed_comes_from_coordinates_when_the_game_gives_none()
    {
        var laps = Drive(2900, 2 * Length + 100, (x, l) => Car(x, l, speed: null) with { X = x, Z = 0 });

        var lap = laps.Single(l => l.Number == 2);
        Assert.All(lap.Path.Skip(1).Where(p => p.Distance > 20), p => Assert.Equal(50, p.SpeedMs, 1));
    }

    [Fact]
    public void Teleport_makes_no_speed_and_a_partial_lap()
    {
        // 2000 m forward in one sample: no 10 km/s speed, and the lap is not a whole one.
        var laps = Drive(2900, Length + 500, (x, l) => Car(x, l, speed: null));
        At(_t + 0.2, Car(2500, 2, speed: null));
        laps.AddRange(Drive(Length + 2510, 2 * Length + 100, (x, l) => Car(x, l, speed: null), _t + 0.2));

        var lap = laps.Single(l => l.Number == 2);
        Assert.True(lap.Flags.HasFlag(FieldLapFlags.Partial));
        Assert.All(lap.Path, p => Assert.True(float.IsNaN(p.SpeedMs) || p.SpeedMs < 120));
    }

    [Fact]
    public async Task Lmu_field_recording_gives_laps_with_game_sectors()
    {
        var laps = await Record(SimHubRecording.LmuField);

        var farfus = laps.Single(l => l.Driver.Name == "Augusto Farfus" && l.LapTimeSeconds is > 129.6 and < 129.7);
        Assert.Equal(129.641, farfus.LapTimeSeconds!.Value, 3);
        Assert.Equal(36.237, farfus.Sectors.S1!.Value, 3);
        Assert.Equal(48.897, farfus.Sectors.S2!.Value, 3);
        Assert.Equal(44.507, farfus.Sectors.S3!.Value, 3);
        Assert.DoesNotContain(laps, l => l.Driver.IsPlayer);
        Assert.True(laps.Select(l => l.Driver.Key).Distinct().Count() >= 10);
    }

    [Fact]
    public async Task Ac_field_recording_gives_laps_for_every_ai_driver()
    {
        var laps = await Record(SimHubRecording.AcField);

        var whole = laps.Where(l => l.Number == 2).ToList();
        Assert.Equal(5, whole.Select(l => l.Driver.Key).Distinct().Count());
        Assert.DoesNotContain(laps, l => l.Driver.IsPlayer);
        foreach (var lap in whole)
        {
            Assert.False(lap.Flags.HasFlag(FieldLapFlags.Partial), lap.Driver.Name);
            Assert.InRange(lap.LapTimeSeconds!.Value, 60, 64);
            Assert.InRange(lap.Sectors.Total!.Value, lap.LapTimeSeconds.Value - 0.3, lap.LapTimeSeconds.Value + 0.3);   // from the clock: AC gives none
            Assert.True(lap.Path.Count > 400);
            Assert.All(lap.Path.Skip(1), p => Assert.True(float.IsNaN(p.SpeedMs) || p.SpeedMs is > 10 and < 100));
        }
    }

    private static async Task<List<FieldLap>> Record(string fixture)
    {
        var recorder = new FieldRecorder(new SectorBoundaries());
        var key = new SessionKey("Bart", 1000, "G", "T", "C", "Race");
        var laps = new List<FieldLap>();
        foreach (var s in await SimHubRecording.SnapshotsAsync(fixture)) laps.AddRange(recorder.OnSnapshot(key, s));
        return laps;
    }
}
