using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Comparison;

public sealed class ReferenceCatalogTests
{
    private const double Length = 3000;
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTelemetryStore _store = new();
    private readonly ReferenceCatalog _catalog;
    private readonly StoredSession _session = new(1, "AC", "Monza", "Mazda MX5 Cup", "Race", "Bart", T0, T0, 3, 61.0);
    private readonly StoredLap _a;
    private long _nextFieldLap = 100;

    public ReferenceCatalogTests()
    {
        _catalog = new ReferenceCatalog(_store);
        _store.Sessions.Add(_session);
        _a = PlayerLap(1, 1, 62.0);
        PlayerLap(2, 2, 61.0);
        PlayerLap(3, 3, 61.5) ;
        _store.Record = _store.Laps[2];
    }

    private StoredLap PlayerLap(long id, int number, double time, bool pit = false)
    {
        var lap = new StoredLap(id, 1, number, time, true, pit, 0.97, T0);
        _store.Laps[id] = lap;
        _store.Points[id] = Enumerable.Range(0, RecordedLap.PointCount)
            .Select(i => new LapPoint(i * 6f, (float)(i * time / 499), 180, 1, 0, 3, 0, i, 0)).ToList();
        return lap;
    }

    private void RivalLap(string name, string car, double time, FieldLapFlags flags = FieldLapFlags.None)
    {
        var id = _nextFieldLap++;
        var driver = new StoredDriver(id * 10, 1, name, name, "7", car, null);
        var lap = new StoredFieldLap(id, driver.Id, 2, time, new SectorTimes(20, 20, time - 40), null, flags, T0);
        _store.TrackFieldLaps.Add(new TrackFieldLap(driver, lap, T0));
        _store.FieldPaths[id] = Enumerable.Range(0, 301)
            .Select(i => new FieldSample(i * 10f, (float)(i * 10 * time / Length), i * 10f, 0, (float)(Length / time))).ToList();
    }

    [Fact]
    public async Task Mine_lists_the_players_other_laps_with_the_record_first()
    {
        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal([2L, 3L], list.Mine.Select(o => o.SourceId));
        Assert.All(list.Mine, o => Assert.Equal(ComparableSource.PlayerLap, o.Source));
    }

    [Fact]
    public async Task Rival_bests_are_one_per_driver_of_the_same_car()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.6);
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.4);
        RivalLap("Fabre", "ks_mazda_mx5_cup", 61.2);
        RivalLap("Bmw", "ks_bmw_m3_e30", 59.0);

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal(["Frison", "Fabre"], list.RivalBests.Select(o => o.DriverName));
        Assert.Equal(60.4, list.RivalBests[0].LapTimeSeconds);
        Assert.All(list.RivalBests, o => Assert.True(o.SameCar));
        Assert.Equal(2, list.RivalLaps["Frison"].Count);
    }

    [Fact]
    public async Task Without_a_matching_car_every_rival_is_offered()
    {
        RivalLap("Bmw", "ks_bmw_m3_e30", 59.0);
        RivalLap("Audi", "Audi R8", 60.0);

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal(["Bmw", "Audi"], list.RivalBests.Select(o => o.DriverName));
        Assert.All(list.RivalBests, o => Assert.False(o.SameCar));
        Assert.Equal(2L, list.Fastest!.SourceId);   // another car is never "the fastest"
    }

    [Fact]
    public async Task Fastest_is_the_quickest_of_player_and_rivals()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.4);

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal(ComparableSource.FieldLap, list.Fastest!.Source);
        Assert.Equal(60.4, list.Fastest.LapTimeSeconds);
    }

    [Fact]
    public async Task Listing_reads_no_paths_and_loading_reads_one()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.4);
        RivalLap("Fabre", "ks_mazda_mx5_cup", 61.2);

        var list = await _catalog.ListAsync(_a, _session, default);
        Assert.Equal(0, _store.FieldPathReads);

        var lap = await _catalog.LoadAsync(list.RivalBests[0], Length, default);

        Assert.Equal(1, _store.FieldPathReads);
        Assert.NotNull(lap);
        Assert.Equal("Frison", lap.DriverName);
        Assert.Equal(RecordedLap.PointCount, lap.Points.Count);
        Assert.Equal(60.4 * 499 / 500, lap.Points[^1].Time, 2);   // the player's grid ends one step short of the line
    }

    [Fact]
    public async Task Partial_and_pit_rival_laps_are_never_offered()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 58.0, FieldLapFlags.Partial);
        RivalLap("Fabre", "ks_mazda_mx5_cup", 58.5, FieldLapFlags.InLap);
        RivalLap("Inglesi", "ks_mazda_mx5_cup", 59.0, FieldLapFlags.OutLap);
        RivalLap("Suorsa", "ks_mazda_mx5_cup", 61.0);

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal(["Suorsa"], list.RivalBests.Select(o => o.DriverName));
    }

    [Fact]
    public async Task A_rival_lap_with_too_little_path_does_not_load()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.4);
        var id = _store.TrackFieldLaps[0].Lap.Id;
        _store.FieldPaths[id] = [.. _store.FieldPaths[id].Where(s => s.Distance < 1500)];   // half a lap

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Null(await _catalog.LoadAsync(list.RivalBests[0], Length, default));
    }

    [Fact]
    public async Task Fastest_is_never_an_invalid_lap()
    {
        // Review: a cut-chicane lap of A's session, faster than the record, became "Fastest".
        var cut = new StoredLap(9, 1, 9, 59.0, false, false, 0.97, T0);
        _store.Laps[9] = cut;
        _store.Points[9] = _store.Points[2];
        RivalLap("Frison", "ks_mazda_mx5_cup", 58.5);
        _store.TrackFieldLaps[0] = _store.TrackFieldLaps[0] with { Lap = _store.TrackFieldLaps[0].Lap with { Valid = false } };
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.8);

        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.Equal(60.8, list.Fastest!.LapTimeSeconds);              // Frison's valid 60.8 — not the cut 59.0 or his invalid 58.5
        Assert.Equal(60.8, list.RivalBests.Single().LapTimeSeconds);   // a rival's best is his best valid lap
        Assert.Contains(list.Mine, o => o.SourceId == 9);              // still selectable by hand
    }

    [Fact]
    public async Task There_is_no_fastest_when_a_is_the_fastest()
    {
        // Final review: with A the record, "Fastest" showed the player's second-best lap — slower than A.
        RivalLap("Frison", "ks_mazda_mx5_cup", 61.4);

        var list = await _catalog.ListAsync(_store.Laps[2], _session, default);   // A = the record, 61.0

        Assert.Null(list.Fastest);
    }
    // ---------------------------------------------------------------- S3b: optimal and AI line

    [Fact]
    public async Task Optimal_is_offered_with_two_suitable_laps_and_loads_their_best_sectors()
    {
        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.NotNull(list.Optimal);
        Assert.Equal(ReferenceTab.Optimal, list.Optimal!.Tab);
        var lap = await _catalog.LoadAsync(list.Optimal, Length, default);
        Assert.NotNull(lap);
        Assert.Equal(ComparableSource.Optimal, lap!.Source);
        Assert.Equal(MiniSectors.Count, lap.SectorSources!.Count);
        Assert.True(lap.LapTimeSeconds <= 61.0 + 0.01);
    }

    [Fact]
    public async Task Ai_line_needs_three_rivals_of_the_same_car()
    {
        RivalLap("Frison", "ks_mazda_mx5_cup", 60.6);
        RivalLap("Fabre", "ks_mazda_mx5_cup", 61.2);
        Assert.Null((await _catalog.ListAsync(_a, _session, default)).AiLine);

        RivalLap("Moyson", "ks_mazda_mx5_cup", 61.8);
        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.NotNull(list.AiLine);
        var lap = await _catalog.LoadAsync(list.AiLine!, Length, default);
        Assert.Equal(ComparableSource.AiLine, lap!.Source);
        Assert.Equal(61.2, lap.LapTimeSeconds, 3);
    }

    [Fact]
    public async Task Optimal_is_built_once_for_the_same_laps()
    {
        // Final review: every click on the tab reloaded every part lap.
        var list = await _catalog.ListAsync(_a, _session, default);
        await _catalog.LoadAsync(list.Optimal!, Length, default);
        var reads = _store.PointReads;

        var again = await _catalog.ListAsync(_a, _session, default);
        Assert.NotNull(await _catalog.LoadAsync(again.Optimal!, Length, default));

        Assert.Equal(reads, _store.PointReads);
    }

    [Fact]
    public async Task Player_only_track_offers_optimal_but_no_ai_line()
    {
        var list = await _catalog.ListAsync(_a, _session, default);

        Assert.NotNull(list.Optimal);
        Assert.Null(list.AiLine);
    }
}
