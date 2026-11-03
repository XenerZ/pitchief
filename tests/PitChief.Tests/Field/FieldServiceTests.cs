using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Field;
using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Field;

public sealed class FieldServiceTests : IAsyncDisposable
{
    private const double Length = 3000;
    private static readonly SessionKey Key1 = new("Bart", 1000, "LMU", "COTA", "GT3", "Race");
    private static readonly SessionKey Key2 = Key1 with { SessionStartUnix = 2000 };
    private static readonly SessionInfo Info = new() { Game = "LMU", TrackId = "COTA", TrackLength = Length };

    private readonly FakeRaceStateStream _stream = new();
    private readonly FakeTelemetryStore _store = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
    private bool _replaying;
    private readonly FieldService _service;
    private int _changes;

    public FieldServiceTests()
    {
        _service = new FieldService(_stream, () => _replaying, _store, _clock, NullLogger<FieldService>.Instance);
        _service.Changed += () => Interlocked.Increment(ref _changes);
        _service.Attach();
    }

    public ValueTask DisposeAsync() => _service.DisposeAsync();

    private static DriverState Car(string key, int? position = null, double distance = 100, int lap = 1, bool pit = false) => new()
    {
        Key = key, Name = key, Position = position, Lap = lap, LapDistance = distance, X = distance, Z = 0, SpeedMs = 50, InPitLane = pit,
    };

    /// <summary>Publishes a snapshot at the fake clock's time and advances the clock by <paramref name="step"/> seconds.</summary>
    private void Publish(SessionKey key, IReadOnlyList<DriverState> drivers, PlayerTelemetry? player = null, bool fieldKnown = true, double step = 0.1)
    {
        var at = _clock.UtcNow;
        var snapshot = new SimSnapshot(at, at, Info, player, drivers, fieldKnown);
        _stream.Publish(new RaceState(key, FuelEstimate.None, at, null, true)
        {
            Info = Info, Player = player, Drivers = drivers, Snapshot = snapshot,
        });
        _clock.Advance(TimeSpan.FromSeconds(step));
    }

    [Fact]
    public async Task Standings_follow_positions_with_intervals_and_gains()
    {
        Publish(Key1,
        [
            Car("A", 2) with { GapToLeader = 1.5, StartPosition = 4 },
            Car("B", 1) with { GapToLeader = 0, StartPosition = 1 },
            Car("C", 3) with { GapToLeader = 4.0, StartPosition = 2 },
            Car("D") with { GapToLeader = null },
        ]);
        await _service.DrainAsync();

        var view = _service.Current;
        Assert.Equal(Key1, view.Session);
        Assert.Equal(["B", "A", "C", "D"], view.Rows.Select(r => r.Driver.Key));
        Assert.Equal(new double?[] { null, 1.5, 2.5, null }, view.Rows.Select(r => r.Interval));
        Assert.Equal([0, 2, -1, 0], view.Rows.Select(r => r.PositionsGained));
        Assert.True(_changes >= 1);
    }

    [Fact]
    public async Task Sector_shades_mark_session_best_personal_best_and_slower()
    {
        var player = new PlayerTelemetry
        {
            Name = "Bart", LapDistance = 100, CurrentSectorIndex = 1,
            LastSectors = new SectorTimes(29.5, 46, 56), BestSectors = new SectorTimes(29.5, 45, 55),
        };
        Publish(Key1,
        [
            Car("A", 1) with { LastSectors = new SectorTimes(30, 41, 52), BestSectors = new SectorTimes(30, 40, 50), BestLap = 120 },
            Car("B", 2) with { LastSectors = new SectorTimes(31, 39, 53), BestSectors = new SectorTimes(31, 39, 51), BestLap = 121.5 },
            Car("Bart", 3) with { IsPlayer = true },
        ], player);
        await _service.DrainAsync();

        var view = _service.Current;
        Assert.Equal(new SectorTimes(29.5, 39, 50), view.SessionBestSectors);
        Assert.Equal(120, view.SessionBestLap);
        var a = view.Rows.Single(r => r.Driver.Key == "A");
        Assert.Equal((SectorShade.PersonalBest, SectorShade.Slower, SectorShade.Slower), a.LastShades);
        var b = view.Rows.Single(r => r.Driver.Key == "B");
        Assert.Equal((SectorShade.PersonalBest, SectorShade.SessionBest, SectorShade.Slower), b.LastShades);
        var me = view.Rows.Single(r => r.Driver.IsPlayer);
        Assert.Equal(new SectorTimes(29.5, 46, 56), me.LastSectors);   // from the player's telemetry
        Assert.Equal((SectorShade.SessionBest, SectorShade.Slower, SectorShade.Slower), me.LastShades);
    }

    /// <summary><paramref name="count"/> rivals side by side crossing the line from lap 1 to lap 2.</summary>
    private void CrossTheLine(SessionKey key, int count)
    {
        for (var d = 2900.0; d <= 3200; d += 10)
            Publish(key, [.. Enumerable.Range(0, count).Select(i => Car($"R{i}", i + 1, d % Length, d < Length ? 1 : 2))]);
    }

    [Fact]
    public async Task Field_laps_are_saved_in_batches()
    {
        CrossTheLine(Key1, 60);   // 60 (partial) laps end in one snapshot
        await _service.DrainAsync();

        var first = Assert.Single(_store.FieldBatches);
        Assert.Equal(FieldService.BatchLaps, first.Count);

        _clock.Advance(FieldService.BatchInterval);
        Publish(Key1, [Car("R0", 1, 200, 2)]);
        await _service.DrainAsync();

        Assert.Equal(2, _store.FieldBatches.Count);
        Assert.Equal(10, _store.FieldBatches[1].Count);
        Assert.Equal(60, _store.FieldBatches.SelectMany(b => b).Select(l => l.Driver.Key).Distinct().Count());
        Assert.All(_store.FieldBatches.SelectMany(b => b), l => Assert.Equal(Key1, l.Session));
    }

    [Fact]
    public async Task Replay_saves_nothing()
    {
        _replaying = true;
        CrossTheLine(Key1, 3);
        _clock.Advance(FieldService.BatchInterval);
        Publish(Key1, [Car("R0", 1, 200, 2), Car("R1", 2, 200, 2), Car("R2", 3, 200, 2)]);
        await _service.DrainAsync();
        await _service.DisposeAsync();

        Assert.Empty(_store.FieldBatches);
        Assert.Equal(3, _service.Current.Rows.Count);
        Assert.Single(_service.Current.Rows.Single(r => r.Driver.Key == "R1").Laps);   // still shown
    }

    [Fact]
    public async Task New_session_clears_the_view()
    {
        CrossTheLine(Key1, 2);
        await _service.DrainAsync();
        Assert.Single(_service.Current.Rows.Single(r => r.Driver.Key == "R0").Laps);

        Publish(Key2, [Car("R0", 1, 300, 1)]);
        await _service.DrainAsync();

        var view = _service.Current;
        Assert.Equal(Key2, view.Session);
        var row = Assert.Single(view.Rows);
        Assert.Empty(row.Laps);
        Assert.Equal(2, _store.FieldBatches.SelectMany(b => b).Count());   // the old session's laps were saved first
    }

    [Fact]
    public async Task Player_best_sectors_are_the_best_of_each_sector()
    {
        // Review: the game's player bests are the sectors of the best lap; a faster S1 on another lap is still the best S1.
        var player = new PlayerTelemetry
        {
            Name = "Bart", LapDistance = 100, LastSectors = new SectorTimes(29.0, 46, 56), BestSectors = new SectorTimes(29.5, 45, 55),
        };
        Publish(Key1, [Car("A", 1) with { BestSectors = new SectorTimes(30, 40, 50) }, Car("Bart", 2) with { IsPlayer = true }], player);
        await _service.DrainAsync();

        var view = _service.Current;
        Assert.Equal(29.0, view.SessionBestSectors.S1);
        Assert.Equal(SectorShade.SessionBest, view.Rows.Single(r => r.Driver.IsPlayer).LastShades.S1);
        Assert.Equal(new SectorTimes(29.0, 45, 55), view.Rows.Single(r => r.Driver.IsPlayer).BestSectors);
    }

    [Fact]
    public async Task Out_laps_do_not_set_best_sectors()
    {
        // Review: a pit-lane shortcut must not turn purple. Boundaries at 1000/2000 m; lap 2 at 50 m/s (S1 20 s), lap 3
        // ends in the pit lane, lap 4 starts there and does its first kilometre at 100 m/s (S1 10 s).
        var player = new PlayerTelemetry { Name = "Bart", LapDistance = 995, CurrentSectorIndex = 1 };
        Publish(Key1, [Car("R", 1, 2900)], player);
        Publish(Key1, [Car("R", 1, 2910)], player with { LapDistance = 1005, CurrentSectorIndex = 2 });
        Publish(Key1, [Car("R", 1, 2920)], player with { LapDistance = 1995, CurrentSectorIndex = 2 });
        Publish(Key1, [Car("R", 1, 2930)], player with { LapDistance = 2005, CurrentSectorIndex = 3 });
        for (var d = 2940.0; d <= 4 * Length + 300; d += 10)
        {
            var pit = d >= 3 * Length - 100 && d < 3 * Length + 200;
            var fast = d >= 3 * Length && d < 3 * Length + 1000;
            Publish(Key1, [Car("R", 1, d % Length, (int)(d / Length) + 1, pit)], step: fast ? 0.1 : 0.2);
        }
        _clock.Advance(FieldService.ViewInterval);
        Publish(Key1, [Car("R", 1, 310, 5)]);
        await _service.DrainAsync();

        var row = _service.Current.Rows.Single();
        Assert.Contains(row.Laps, l => l.Flags.HasFlag(FieldLapFlags.OutLap) && l.Sectors.S1 < 11);
        Assert.Equal(20, row.BestSectors.S1!.Value, 1);
    }

    [Fact]
    public async Task A_cancelled_store_call_does_not_stop_the_service()
    {
        // Review: a timeout surfacing as TaskCanceledException killed the consumer for good.
        _store.FieldSaveFailure = () => new TaskCanceledException("store timeout");
        CrossTheLine(Key1, 60);
        await _service.DrainAsync();
        _clock.Advance(FieldService.ViewInterval);
        Publish(Key1, [Car("R0", 1, 400, 2)]);
        await _service.DrainAsync();

        Assert.Equal(400, Assert.Single(_service.Current.Rows).Driver.LapDistance);
    }

    [Fact]
    public async Task Rival_sectors_come_from_the_clock_when_the_game_gives_none()
    {
        // AC: no opponent sectors; the player's sector changes teach the boundaries (1000 m, 2000 m).
        var player = new PlayerTelemetry { Name = "Bart", LapDistance = 995, CurrentSectorIndex = 1 };
        Publish(Key1, [Car("R", 1, 2900)], player);
        Publish(Key1, [Car("R", 1, 2910)], player with { LapDistance = 1005, CurrentSectorIndex = 2 });
        Publish(Key1, [Car("R", 1, 2920)], player with { LapDistance = 1995, CurrentSectorIndex = 2 });
        Publish(Key1, [Car("R", 1, 2930)], player with { LapDistance = 2005, CurrentSectorIndex = 3 });
        for (var d = 2940.0; d <= Length + 1100; d += 10) Publish(Key1, [Car("R", 1, d % Length, d < Length ? 1 : 2)], step: 0.2);
        _clock.Advance(FieldService.ViewInterval);
        Publish(Key1, [Car("R", 1, 1110, 2)]);
        await _service.DrainAsync();

        Assert.Equal(20, _service.Current.Rows.Single().CurrentSectors.S1!.Value, 1);   // 1000 m at 50 m/s
    }

    [Fact]
    public async Task An_hour_of_thirty_cars_does_not_back_up_the_stream()
    {
        // The LMU recording (17 rivals) looped with 13 clones: 30 cars. The consumer must keep up with 50x real time
        // (an hour of racing in 72 s), so at 10 Hz the queue never grows; the view is published at most 4 times a second.
        var recording = await SimHubRecording.SnapshotsAsync(SimHubRecording.LmuField);
        var span = recording[^1].ReceivedAt - recording[0].ReceivedAt + TimeSpan.FromSeconds(0.1);
        const int Snapshots = 6_000;   // 10 minutes; the rate is what is measured
        var states = new List<RaceState>(Snapshots);
        for (var i = 0; i < Snapshots; i++)
        {
            var loop = i / recording.Count;
            var s = recording[i % recording.Count];
            var shift = span * loop;
            var rivals = s.Drivers.Where(d => !d.IsPlayer).ToList();
            var drivers = s.Drivers.Concat(rivals.Take(13).Select(d => d with { Key = d.Key + "+", Position = d.Position + 20 })).ToList();
            var snapshot = s with { ReceivedAt = s.ReceivedAt + shift, PacketTime = s.PacketTime + shift, Drivers = drivers };
            states.Add(new RaceState(Key1, FuelEstimate.None, snapshot.ReceivedAt, null, true)
            {
                Info = s.Session, Player = s.Player, Drivers = drivers, Snapshot = snapshot,
            });
        }
        Assert.Equal(30, states[0].Drivers.Count(d => !d.IsPlayer));

        var watch = Stopwatch.StartNew();
        foreach (var state in states)
        {
            _clock.UtcNow = state.Snapshot!.ReceivedAt;
            _stream.Publish(state);
            if (_service.QueueLength >= 100) await _service.DrainAsync();
        }
        await _service.DrainAsync();
        watch.Stop();

        var simulated = states[^1].Snapshot!.ReceivedAt - states[0].Snapshot!.ReceivedAt;
        Assert.True(simulated / watch.Elapsed >= 50, $"processed {simulated / watch.Elapsed:0}x real time");
        Assert.InRange(_changes, 1, simulated.TotalSeconds * 4 + 2);
        Assert.NotEmpty(_store.FieldBatches);
    }

    [Fact]
    public async Task Gaps_come_from_the_gaps_to_the_player_when_the_game_gives_none_to_the_leader()
    {
        // Final review: AC gives no gap to the leader, only to the player (negative = ahead).
        Publish(Key1,
        [
            Car("A", 1) with { GapToPlayer = -3 },
            Car("Bart", 2) with { IsPlayer = true },
            Car("C", 3) with { GapToPlayer = 2.5 },
        ]);
        await _service.DrainAsync();

        var rows = _service.Current.Rows;
        Assert.Equal(new double?[] { null, 3, 5.5 }, rows.Select(r => r.GapToLeader is { } g ? Math.Round(g, 3) : (double?)null));
        Assert.Equal(new double?[] { null, 3, 2.5 }, rows.Select(r => r.Interval is { } i ? Math.Round(i, 3) : (double?)null));
    }

    [Fact]
    public async Task Gaps_are_timed_from_where_the_car_ahead_was()
    {
        // Smoke test 2026-11-03: SimHub's gaps are estimates up to ~2 s off. At 50 m/s, B runs 100 m (2 s) behind A and
        // C (the player) 250 m (5 s) behind A; the game's gaps are deliberately wrong.
        for (var t = 0; t <= 100; t++)
        {
            var a = 1000 + t * 5.0;
            Publish(Key1,
            [
                Car("A", 1, a) with { GapToLeader = 0 },
                Car("B", 2, a - 100) with { GapToLeader = 9, GapToPlayer = -9 },
                Car("C", 3, a - 250) with { IsPlayer = true, GapToLeader = 9 },
            ]);
        }
        await _service.DrainAsync();

        var rows = _service.Current.Rows;
        Assert.Equal(2, rows[1].GapToLeader!.Value, 1);
        Assert.Equal(2, rows[1].Interval!.Value, 1);
        Assert.Equal(5, rows[2].GapToLeader!.Value, 1);
        Assert.Equal(3, rows[2].Interval!.Value, 1);
        Assert.Equal(-3, rows[1].GapToPlayer!.Value, 1);   // B is 3 s ahead of the player
        Assert.Equal(-5, rows[0].GapToPlayer!.Value, 1);
        Assert.Null(rows[2].GapToPlayer);
    }

    [Fact]
    public async Task Gaps_across_the_line_use_the_race_distance()
    {
        // B is on the previous lap's last 100 m while A has just started a new lap: still 2 s, not a lap.
        for (var t = 0; t <= 100; t++)
        {
            var a = 2600 + t * 5.0;   // A crosses the line at t = 80
            Publish(Key1,
            [
                Car("A", 1, a % Length, a < Length ? 1 : 2),
                Car("B", 2, (a - 100) % Length, a - 100 < Length ? 1 : 2),
            ]);
        }
        await _service.DrainAsync();

        Assert.Equal(2, _service.Current.Rows[1].GapToLeader!.Value, 1);
    }

    [Fact]
    public async Task The_players_laps_are_in_the_view_but_never_saved()
    {
        // S3a: the sector comparison and the Standings row need the player's laps; they stay out of field_laps.
        PlayerTelemetry Player(int completed, double? last, SectorTimes sectors)
            => new() { Name = "Bart", LapDistance = 100, CompletedLaps = completed, LastLapTime = last, LastSectors = sectors };
        var me = Car("Bart", 1) with { IsPlayer = true };
        Publish(Key1, [me], Player(1, 63.0, new SectorTimes(24, 19, 20)));          // first sighting: lap 1 is not seen whole
        Publish(Key1, [me], Player(2, 61.9, new SectorTimes(23.3, 18.6, 20.0)));
        Publish(Key1, [me], Player(2, 61.9, new SectorTimes(23.3, 18.6, 20.0)));    // repeats add nothing
        _clock.Advance(FieldService.ViewInterval);
        Publish(Key1, [me], Player(3, 62.4, new SectorTimes(23.1, 18.9, 20.4)));
        _clock.Advance(FieldService.BatchInterval);
        Publish(Key1, [me], Player(3, 62.4, new SectorTimes(23.1, 18.9, 20.4)));
        await _service.DrainAsync();

        var laps = _service.Current.Rows.Single().Laps;
        Assert.Equal([2, 3], laps.Select(l => l.Number));
        Assert.Equal(new SectorTimes(23.3, 18.6, 20.0), laps[0].Sectors);
        Assert.Empty(_store.FieldBatches.SelectMany(b => b));
    }

    [Fact]
    public async Task A_player_lap_time_one_packet_late_is_waited_for()
    {
        // Review: SimHub can raise CompletedLaps a packet before LastLapTime; lap 5 must not take lap 4's time.
        PlayerTelemetry Player(int completed, double last, SectorTimes sectors)
            => new() { Name = "Bart", LapDistance = 100, CompletedLaps = completed, LastLapTime = last, LastSectors = sectors };
        var me = Car("Bart", 1) with { IsPlayer = true };
        var lap4 = new SectorTimes(37, 33, 33);
        var lap5 = new SectorTimes(36.8, 32.9, 32.6);
        Publish(Key1, [me], Player(4, 103.0, lap4));
        Publish(Key1, [me], Player(5, 103.0, lap4));     // the count is new, the time still lap 4's
        Publish(Key1, [me], Player(5, 102.3, lap5));
        _clock.Advance(FieldService.ViewInterval);
        Publish(Key1, [me], Player(5, 102.3, lap5));
        await _service.DrainAsync();

        var lap = Assert.Single(_service.Current.Rows.Single().Laps);
        Assert.Equal(5, lap.Number);
        Assert.Equal(102.3, lap.LapTimeSeconds);
        Assert.Equal(lap5, lap.Sectors);
    }
}
