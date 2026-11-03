using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Comparison;

public sealed class SpeedMarkersTests
{
    private const double Length = 3000;
    private static double At(int i) => i * Length / (RecordedLap.PointCount - 1);
    private static int Index(double metres) => (int)Math.Round(metres / Length * (RecordedLap.PointCount - 1));

    /// <summary>
    /// 200 km/h, braking from <paramref name="brakeAt"/> to 80 km/h at 1100 m, flat to <paramref name="throttleAt"/>, then up
    /// to 200 again by 1400 m; <paramref name="ripple"/> km/h of noise on the straight. Rival-like: no pedal channels.
    /// </summary>
    internal static List<LapPoint> Lap(double brakeAt = 1000, double throttleAt = 1130, double ripple = 0, bool pedals = false)
    {
        var list = new List<LapPoint>();
        for (var i = 0; i < RecordedLap.PointCount; i++)
        {
            var d = At(i);
            double v = d < brakeAt ? 200 + ripple * Math.Sin(d / 7.0)
                : d < 1100 ? 200 - 120 * (d - brakeAt) / (1100 - brakeAt)
                : d < throttleAt ? 80
                : d < 1400 ? 80 + 120 * (d - throttleAt) / (1400 - throttleAt)
                : 200;
            var brake = pedals ? (d >= brakeAt && d < 1100 ? 0.8f : 0f) : float.NaN;
            var throttle = pedals ? (d >= brakeAt && d < throttleAt ? 0f : 1f) : float.NaN;
            list.Add(new LapPoint((float)d, (float)(d / 50), (float)v, throttle, brake, float.NaN, float.NaN, (float)d, 0));
        }
        return list;
    }

    private static readonly Corner Turn = new(1, Index(1100), Index(900), Index(1350));

    [Fact]
    public void Braking_minimum_and_throttle_are_found_from_speed()
    {
        var m = SpeedMarkers.Find(Lap(), Turn);

        Assert.InRange(At(m.BrakeIndex!.Value), 994, 1010);
        Assert.InRange(At(m.ApexIndex), 1094, 1106);
        Assert.InRange(At(m.ThrottleIndex!.Value), 1124, 1140);
    }

    [Fact]
    public void Small_ripples_are_not_braking()
    {
        var m = SpeedMarkers.Find(Lap(ripple: 3), Turn);

        Assert.InRange(At(m.BrakeIndex!.Value), 985, 1010);
    }

    [Fact]
    public void A_corner_without_a_speed_drop_has_no_braking()
    {
        var flat = Lap().Select(p => p with { SpeedKmh = 150 }).ToList();
        var m = SpeedMarkers.Find(flat, Turn);

        Assert.Null(m.BrakeIndex);
        Assert.Null(m.ThrottleIndex);
    }

    [Fact]
    public void Rival_comparison_comments_come_from_speed_markers()
    {
        // A (the player, with pedals) brakes at 1000 m, B (a rival, no pedals) at 1015 m.
        var result = new LapAnalyzer().Compare(Lap(pedals: true), Lap(brakeAt: 1015), [Turn]);

        var corner = Assert.Single(result.Corners);
        Assert.InRange(corner.BrakePointDiffMeters!.Value, 9, 21);
        Assert.Contains(corner.Comments, c => c.Kind == CornerCommentKind.BrakesEarlier);
    }

    [Fact]
    public async Task Player_and_rival_of_the_same_recording_give_close_markers()
    {
        // LMU COTA (the game gives rivals' speed): the player's lap 2 and an AI lap, on the same corners. Different drivers
        // brake in different places, so most corners - not all - agree within 40 m. (The AC field fixture's leaderboard
        // was recorded by a separate process and glued on, which makes its rival timing too uneven for this.)
        var (playerLaps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.LmuField);
        var player = playerLaps.Single(l => l.Number == 2);
        var corners = CornerDetector.Detect(player.Points);
        Assert.NotEmpty(corners);

        var recorder = new FieldRecorder(new SectorBoundaries());
        var key = new SessionKey("B", 1, "G", "T", "C", "R");
        var rival = (await SimHubRecording.SnapshotsAsync(SimHubRecording.LmuField))
            .SelectMany(s => recorder.OnSnapshot(key, s))
            .First(l => !l.Flags.HasFlag(FieldLapFlags.Partial) && l.LapTimeSeconds is not null);
        var rivalPoints = FieldLapResampler.Resample(rival.Path, rival.LapTimeSeconds!.Value, player.TrackLength);

        var compared = 0;
        var close = 0;
        foreach (var corner in corners)
        {
            var a = SpeedMarkers.Find(player.Points, corner);
            var b = SpeedMarkers.Find(rivalPoints, corner);
            if (a.BrakeIndex is not { } ba || b.BrakeIndex is not { } bb) continue;
            compared++;
            if (Math.Abs(player.Points[ba].Distance - rivalPoints[bb].Distance) < 40) close++;
            Assert.InRange(Math.Abs(player.Points[a.ApexIndex].Distance - rivalPoints[b.ApexIndex].Distance), 0, 60);
        }
        Assert.True(compared >= 6, $"only {compared} corners with braking on both laps");
        Assert.True(close >= compared * 0.7, $"{close} of {compared} braking points within 40 m");
    }

    [Fact]
    public void A_lap_whose_minimum_comes_before_the_corner_apex_gets_no_lap_long_offsets()
    {
        // Review: corners come from a third lap; when A's own minimum (and pick-up) is earlier, a wrapped offset read as
        // "throttle 2976 m later".
        // B picks up right at the corner's apex (1100 m); A does everything 3 points (18 m) earlier.
        var b = Lap(throttleAt: 1100);
        var a = b.Select((p, i) => p with { SpeedKmh = b[Math.Min(i + 3, b.Count - 1)].SpeedKmh }).ToList();

        foreach (var (x, y) in new[] { (a, b), (b, a) })
        {
            var corner = Assert.Single(new LapAnalyzer().Compare(x, y, [Turn]).Corners);
            Assert.InRange(corner.ThrottlePointDiffMeters!.Value, -60, 60);
            Assert.InRange(corner.BrakePointDiffMeters!.Value, -60, 60);
            Assert.DoesNotContain(corner.Comments, c => c.Amount > 100);
        }
    }

    [Fact]
    public void The_same_lap_as_player_and_as_rival_compares_as_equal()
    {
        // Review: the rival grid must be the player's (i × L / 500), or every rival comparison is off by a grid step.
        var samples = new List<LapSample>();
        var path = new List<PitChief.Telemetry.Field.FieldSample>();
        var source = Lap();
        for (var d = 0.0; d < Length; d += 7)
        {
            var i = Math.Min(Index(d), RecordedLap.PointCount - 1);
            var v = source[i].SpeedKmh / 3.6f;
            samples.Add(new LapSample(d, d / 50, v, 0.5, 0.1, 3, 0, d, 0, false));
            path.Add(new PitChief.Telemetry.Field.FieldSample((float)d, (float)(d / 50), (float)d, 0, v));
        }
        var player = LapResampler.Resample(samples, Length).Points.Select(p => p with { Throttle = float.NaN, Brake = float.NaN }).ToList();
        var rival = FieldLapResampler.Resample(path, Length / 50, Length);

        Assert.Equal(player.Select(p => p.Distance), rival.Select(p => p.Distance));
        var corner = Assert.Single(new LapAnalyzer().Compare(player, rival, [Turn]).Corners);
        Assert.InRange(corner.BrakePointDiffMeters!.Value, -1, 1);
        Assert.InRange(corner.ThrottlePointDiffMeters!.Value, -1, 1);
        Assert.InRange(corner.ApexSpeedDiffKmh, -1, 1);
    }

    [Fact]
    public void One_grid_step_of_difference_is_not_a_comment()
    {
        // Final review: on a 5.5 km track one grid step is 11 m, over the 8 m threshold: every corner said "brake 11 m earlier".
        const double longTrack = 5500;
        List<LapPoint> On(double brakeAt) => [.. Lap(brakeAt).Select(p => p with { Distance = p.Distance * (float)(longTrack / Length) })];
        var turn = Turn;

        var corner = Assert.Single(new LapAnalyzer().Compare(On(1000), On(1006), [turn]).Corners);   // ≈ one step later on the long track

        Assert.DoesNotContain(corner.Comments, c => c.Kind is CornerCommentKind.BrakesEarlier or CornerCommentKind.LaterOnThrottle);
    }
}
