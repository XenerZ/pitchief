using Microsoft.Data.Sqlite;
using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.Tests.Fakes;

using PitChief.Core.Race;
using PitChief.Telemetry.Field;

namespace PitChief.Tests.Telemetry;

public sealed class SqliteTelemetryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-store-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly CancellationToken _ct = CancellationToken.None;

    public SqliteTelemetryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string DbPath => Path.Combine(_dir, "sessions.db");
    private SqliteTelemetryStore NewStore() => new(DbPath, _clock);

    private static SessionKey Key(string car = "GT3", string type = "Practice", long start = 1000, string driver = "Bart", string track = "Monza")
        => new(driver, start, "AC", track, car, type);

    private static RecordedLap Lap(
        SessionKey? key = null, int number = 1, double time = 90, bool valid = true, bool pit = false, bool partial = false)
    {
        var pts = Enumerable.Range(0, 500)
            .Select(i => new LapPoint(i, i * (float)time / 500f, 150, float.NaN, 0, 3, 0, i, i))
            .ToList();
        return new RecordedLap(key ?? Key(), number, time, valid, pit, 0.95, 5000, pts, partial);
    }

    [Fact]
    public async Task Saving_laps_creates_session_and_lists_them()
    {
        await using var store = NewStore();
        var id1 = await store.SaveLapAsync(Lap(number: 1, time: 91), _ct);
        _clock.Advance(TimeSpan.FromMinutes(2));
        var id2 = await store.SaveLapAsync(Lap(number: 2, time: 89.5, valid: false), _ct);

        var sessions = await store.GetSessionsAsync(_ct);
        var s = Assert.Single(sessions);
        Assert.Equal(("AC", "Monza", "GT3", "Practice", "Bart"), (s.Game, s.Track, s.Car, s.SessionType, s.Driver));
        Assert.Equal(2, s.LapCount);
        Assert.Equal(91, s.BestLapSeconds);   // only valid lap
        Assert.Equal(_clock.UtcNow, s.LastLapAt);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1000), s.StartedAt);

        var laps = await store.GetLapsAsync(s.Id, _ct);
        Assert.Equal(new[] { 1, 2 }, laps.Select(l => l.Number));
        Assert.Equal(id1, laps[0].Id);
        Assert.Equal(id2, laps[1].Id);
        Assert.Equal(89.5, laps[1].LapTimeSeconds);
        Assert.False(laps[1].Valid);
        Assert.Equal(0.95, laps[0].Coverage);

        var pts = await store.GetPointsAsync(id1, _ct);
        Assert.Equal(500, pts.Count);
        Assert.True(float.IsNaN(pts[7].Throttle));
        Assert.Equal(499f, pts[499].Distance);
    }

    [Fact]
    public async Task New_key_within_5_minutes_continues_session()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(start: 1000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(4));
        // CrewChief restarted by the watchdog: new start time and driver, same game/track/car/type.
        await store.SaveLapAsync(Lap(Key(start: 2000, driver: "Bart2"), 1), _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Equal(2, s.LapCount);
    }

    [Fact]
    public async Task Partial_lap_is_stored_but_never_the_session_best_or_record()
    {
        await using var store = NewStore();
        var partial = await store.SaveLapAsync(Lap(number: 1, time: 70, valid: false, partial: true), _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Null(s.BestLapSeconds);
        Assert.Null(await store.GetSessionBestAsync(s.Id, _ct));
        Assert.Null(await store.GetRecordAsync("AC", "Monza", "GT3", _ct));
        var stored = (await store.GetLapAsync(partial, _ct))!;
        Assert.True(stored.Partial);
        Assert.False(stored.Pit);

        var full = await store.SaveLapAsync(Lap(number: 2, time: 95, valid: false), _ct);
        Assert.Equal(full, (await store.GetSessionBestAsync(s.Id, _ct))!.Id);
        Assert.Equal(full, (await store.GetRecordAsync("AC", "Monza", "GT3", _ct))!.Id);
        Assert.False((await store.GetLapAsync(full, _ct))!.Partial);
    }

    [Fact]
    public async Task Same_key_continues_its_session_after_a_long_pause_and_keeps_the_session_best()
    {
        await using var store = NewStore();
        var best = await store.SaveLapAsync(Lap(Key(start: 1000), 1, time: 88), _ct);
        _clock.Advance(TimeSpan.FromMinutes(8)); // a long stop in the garage, same CrewChief session
        await store.SaveLapAsync(Lap(Key(start: 1000), 2, time: 92), _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Equal(2, s.LapCount);
        Assert.Equal(1000, s.LastStartUnix);
        Assert.Equal(best, (await store.GetSessionBestAsync(s.Id, _ct))!.Id);
    }

    [Fact]
    public async Task Same_key_is_matched_before_a_newer_session_of_the_same_track()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(start: 1000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(10));
        await store.SaveLapAsync(Lap(Key(start: 2000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await store.SaveLapAsync(Lap(Key(start: 1000), 2), _ct);

        var sessions = await store.GetSessionsAsync(_ct);
        Assert.Equal(2, sessions.Count);
        Assert.Equal(2, sessions.Single(s => s.LastStartUnix == 1000).LapCount);
    }

    [Fact]
    public async Task Version_1_database_is_migrated_in_place_without_recovery()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE schema_version (version INTEGER NOT NULL);
                INSERT INTO schema_version VALUES (1);
                CREATE TABLE sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                    session_type TEXT NOT NULL, driver TEXT NOT NULL,
                    started_at INTEGER NOT NULL, last_lap_at INTEGER NOT NULL);
                CREATE TABLE laps (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    session_id INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                    number INTEGER NOT NULL, time_ms INTEGER NOT NULL,
                    valid INTEGER NOT NULL, pit INTEGER NOT NULL, coverage REAL NOT NULL,
                    recorded_at INTEGER NOT NULL, points BLOB NOT NULL);
                INSERT INTO sessions(game, track, car, session_type, driver, started_at, last_lap_at)
                VALUES ('AC', 'Monza', 'GT3', 'Practice', 'Bart', 1000000, 1000000);
                INSERT INTO laps(session_id, number, time_ms, valid, pit, coverage, recorded_at, points)
                VALUES (1, 1, 90000, 1, 0, 0.9, 1000000, X'00');
                """;
            cmd.ExecuteNonQuery();
        }

        await using var store = NewStore();
        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Null(store.LastError);
        Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
        Assert.Null(s.LastStartUnix);

        await store.SaveLapAsync(Lap(Key(start: 1000)), _ct);
        Assert.Equal(2, (await store.GetSessionsAsync(_ct)).Count); // the old row is long past the window: a new session
        using var check = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        check.Open();
        using var version = check.CreateCommand();
        version.CommandText = "SELECT version FROM schema_version";
        Assert.Equal((long)SqliteTelemetryStore.SchemaVersion, version.ExecuteScalar());
    }

    [Fact]
    public async Task New_key_after_5_minutes_or_other_car_starts_new_session()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(start: 1000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        await store.SaveLapAsync(Lap(Key(start: 2000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await store.SaveLapAsync(Lap(Key(start: 2000, car: "Mini"), 1), _ct);
        await store.SaveLapAsync(Lap(Key(start: 2000, type: "Race"), 1), _ct);

        Assert.Equal(4, (await store.GetSessionsAsync(_ct)).Count);
    }

    [Fact]
    public async Task NewSession_marker_key_never_creates_its_own_session()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(type: "Qualify", start: 1000), 1), _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await store.SaveLapAsync(Lap(Key(type: SessionKey.NewSessionSegment, start: 1000), 2), _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await store.SaveLapAsync(Lap(Key(type: SessionKey.NewSessionSegment, start: 5555), 3), _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Equal("Qualify", s.SessionType);
        Assert.Equal(3, s.LapCount);
    }

    [Fact]
    public async Task NewSession_marker_without_typed_session_is_stored_as_Unknown_type()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(type: SessionKey.NewSessionSegment), 1), _ct);
        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Equal("Unknown", s.SessionType);
    }

    [Fact]
    public async Task Record_is_fastest_valid_non_pit_lap_across_sessions()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(start: 1), 1, 92), _ct);
        _clock.Advance(TimeSpan.FromHours(1));
        await store.SaveLapAsync(Lap(Key(start: 2), 1, 88, valid: false), _ct);       // invalid
        await store.SaveLapAsync(Lap(Key(start: 2), 2, 87, pit: true), _ct);          // pit
        var best = await store.SaveLapAsync(Lap(Key(start: 2), 3, 89), _ct);
        await store.SaveLapAsync(Lap(Key(start: 2, car: "Mini"), 1, 80), _ct);        // other car

        var rec = await store.GetRecordAsync("AC", "Monza", "GT3", _ct);
        Assert.NotNull(rec);
        Assert.Equal(best, rec!.Id);
        Assert.Equal(89, rec.LapTimeSeconds);
        Assert.Null(await store.GetRecordAsync("AC", "Spa", "GT3", _ct));
    }

    [Fact]
    public async Task Record_falls_back_to_fastest_non_pit_lap_when_none_valid()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(number: 1, time: 85, pit: true), _ct);
        await store.SaveLapAsync(Lap(number: 2, time: 90, valid: false), _ct);
        var fastest = await store.SaveLapAsync(Lap(number: 3, time: 88, valid: false), _ct);

        var rec = await store.GetRecordAsync("AC", "Monza", "GT3", _ct);
        Assert.Equal(fastest, rec!.Id);
        Assert.False(rec.Valid);

        await store.SaveLapAsync(Lap(number: 4, time: 95), _ct);     // slower but valid wins
        rec = await store.GetRecordAsync("AC", "Monza", "GT3", _ct);
        Assert.Equal(95, rec!.LapTimeSeconds);
        Assert.True(rec.Valid);
    }

    [Fact]
    public async Task Session_best_falls_back_to_fastest_non_pit_lap_when_none_valid()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(number: 1, time: 80, pit: true), _ct);
        await store.SaveLapAsync(Lap(number: 2, time: 90, valid: false), _ct);
        var fastest = await store.SaveLapAsync(Lap(number: 3, time: 88, valid: false), _ct);
        var sid = (await store.GetSessionsAsync(_ct)).Single().Id;

        var best = await store.GetSessionBestAsync(sid, _ct);
        Assert.Equal(fastest, best!.Id);
        Assert.False(best.Valid);
        Assert.Equal(88, (await store.GetSessionsAsync(_ct)).Single().BestLapSeconds);

        var valid = await store.SaveLapAsync(Lap(number: 4, time: 99), _ct);
        Assert.Equal(valid, (await store.GetSessionBestAsync(sid, _ct))!.Id);
        Assert.Null(await store.GetSessionBestAsync(9999, _ct));
    }

    [Fact]
    public async Task Get_lap_by_id_returns_its_metadata_or_null()
    {
        await using var store = NewStore();
        var id = await store.SaveLapAsync(Lap(number: 7, time: 91.25, valid: false, pit: true), _ct);
        var sid = (await store.GetSessionsAsync(_ct)).Single().Id;

        var lap = await store.GetLapAsync(id, _ct);
        Assert.NotNull(lap);
        Assert.Equal((id, sid, 7, 91.25, false, true), (lap!.Id, lap.SessionId, lap.Number, lap.LapTimeSeconds, lap.Valid, lap.Pit));
        Assert.Null(await store.GetLapAsync(id + 1000, _ct));
    }

    [Fact]
    public async Task Retention_keeps_60_recent_plus_session_best_record_and_referenced()
    {
        await using var store = NewStore();
        var ids = new List<long>();
        for (var n = 1; n <= 70; n++)
        {
            // lap 3 is the fastest valid lap (best + record); lap 5 is referenced.
            var time = n == 3 ? 80 : 100 + n;
            ids.Add(await store.SaveLapAsync(Lap(number: n, time: time), _ct));
            if (n == 5)
                await store.SetReferenceAsync("AC", "Monza", "GT3", new ReferenceChoice(ReferenceKind.Lap, ids[4]), _ct);
        }

        var sid = (await store.GetSessionsAsync(_ct)).Single().Id;
        var kept = (await store.GetLapsAsync(sid, _ct)).Select(l => l.Number).ToHashSet();

        Assert.Equal(62, kept.Count);
        Assert.Contains(3, kept);
        Assert.Contains(5, kept);
        for (var n = 11; n <= 70; n++) Assert.Contains(n, kept);
        foreach (var n in new[] { 1, 2, 4, 6, 7, 8, 9, 10 }) Assert.DoesNotContain(n, kept);
        Assert.Equal(ids[2], (await store.GetRecordAsync("AC", "Monza", "GT3", _ct))!.Id);
    }

    [Fact]
    public async Task Retention_keeps_fallback_best_when_no_lap_is_valid()
    {
        await using var store = NewStore();
        long fastest = 0;
        for (var n = 1; n <= 65; n++)
        {
            var id = await store.SaveLapAsync(Lap(number: n, time: n == 1 ? 70 : 100, valid: false), _ct);
            if (n == 1) fastest = id;
        }
        var sid = (await store.GetSessionsAsync(_ct)).Single().Id;
        Assert.Equal(fastest, (await store.GetSessionBestAsync(sid, _ct))!.Id);
        Assert.Equal(fastest, (await store.GetRecordAsync("AC", "Monza", "GT3", _ct))!.Id);
        Assert.Equal(61, (await store.GetLapsAsync(sid, _ct)).Count);
    }

    [Fact]
    public async Task Reference_choice_defaults_to_session_best_and_persists()
    {
        long lapId;
        await using (var store = NewStore())
        {
            Assert.Equal(new ReferenceChoice(ReferenceKind.SessionBest, null), await store.GetReferenceAsync("AC", "Monza", "GT3", _ct));
            lapId = await store.SaveLapAsync(Lap(), _ct);
            await store.SetReferenceAsync("AC", "Monza", "GT3", new ReferenceChoice(ReferenceKind.Record, null), _ct);
            await store.SetReferenceAsync("AC", "Monza", "GT3", new ReferenceChoice(ReferenceKind.Lap, lapId), _ct);
        }
        await using var again = NewStore();
        Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, lapId), await again.GetReferenceAsync("AC", "Monza", "GT3", _ct));
        Assert.Equal(new ReferenceChoice(ReferenceKind.SessionBest, null), await again.GetReferenceAsync("AC", "Spa", "GT3", _ct));
    }

    [Fact]
    public async Task Track_map_roundtrips_and_survives_new_laps()
    {
        await using var store = NewStore();
        Assert.Null((await store.GetTrackAsync("AC", "Monza", "GT3", _ct)).Length);
        var corners = new List<Corner> { new(1, 100, 80, 120), new(2, 490, 470, 10) };
        await store.SaveTrackAsync("AC", "Monza", "GT3", 5793.5, corners, _ct);
        await store.SaveLapAsync(Lap(), _ct);   // must not wipe the track row

        var (len, back) = await store.GetTrackAsync("AC", "Monza", "GT3", _ct);
        Assert.Equal(5793.5, len);
        Assert.Equal(corners, back);
    }

    [Fact]
    public async Task Track_map_from_an_older_corner_detector_is_not_returned()
    {
        // Maps saved before the shape-based detector (a bare JSON array) missed corners; the caller recomputes them.
        await using (var store = NewStore())
            await store.SaveTrackAsync("AC", "Monza", "GT3", 2400, [new(1, 100, 80, 120)], _ct);
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """UPDATE track_cars SET corners = '[{"Number":1,"ApexIndex":100,"EntryIndex":80,"ExitIndex":120}]'""";
            cmd.ExecuteNonQuery();
        }

        await using var again = NewStore();
        var (len, back) = await again.GetTrackAsync("AC", "Monza", "GT3", _ct);
        Assert.Equal(2400, len);
        Assert.Null(back);
    }

    [Fact]
    public async Task Constructing_touches_no_file_and_the_first_operation_opens_the_database()
    {
        var path = Path.Combine(_dir, "sub", "sessions.db");
        await using var store = new SqliteTelemetryStore(path, _clock);

        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        Assert.Equal(TelemetryStoreProblem.None, store.Problem);

        Assert.Empty(await store.GetSessionsAsync(_ct));
        Assert.True(File.Exists(path));
        Assert.Equal(TelemetryStoreProblem.None, store.Problem);
    }

    [Fact]
    public async Task Initialization_runs_off_the_calling_thread()
    {
        var caller = Environment.CurrentManagedThreadId;
        var initThread = 0;
        await using var store = new SqliteTelemetryStore(DbPath, new ThreadRecordingClock(_clock, id => initThread = id));
        File.WriteAllText(DbPath, "garbage garbage garbage " + new string('x', 500)); // recovery reads the clock

        await store.InitializeAsync();

        Assert.Equal(TelemetryStoreProblem.Recovered, store.Problem);
        Assert.NotEqual(0, initThread);
        Assert.NotEqual(caller, initThread);
    }

    [Fact]
    public async Task Failed_initialization_reports_unavailable_for_every_operation()
    {
        Directory.CreateDirectory(DbPath); // a folder where the database file should be: it cannot be opened
        await using var store = NewStore();

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetSessionsAsync(_ct));
        Assert.Equal(TelemetryStoreProblem.Unavailable, store.Problem);
        Assert.False(string.IsNullOrEmpty(store.LastError));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveLapAsync(Lap(), _ct));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.SetReferenceAsync("AC", "Monza", "GT3", new ReferenceChoice(ReferenceKind.Record, null), _ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetLapAsync(1, _ct));
        Assert.True(Directory.Exists(DbPath)); // left alone, not "recovered"
        Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
    }

    /// <summary>Records the thread that first reads the time.</summary>
    private sealed class ThreadRecordingClock(PitChief.Core.IClock inner, Action<int> onRead) : PitChief.Core.IClock
    {
        private int _seen;

        public DateTimeOffset UtcNow
        {
            get
            {
                if (Interlocked.Exchange(ref _seen, 1) == 0) onRead(Environment.CurrentManagedThreadId);
                return inner.UtcNow;
            }
        }
    }

    [Fact]
    public async Task Corrupt_database_is_moved_aside_and_recreated()
    {
        File.WriteAllText(DbPath, "this is definitely not a sqlite database, just garbage text " + new string('x', 500));

        await using var store = NewStore();
        await store.InitializeAsync();

        Assert.False(string.IsNullOrEmpty(store.LastError));
        Assert.Equal(TelemetryStoreProblem.Recovered, store.Problem);
        var moved = Assert.Single(Directory.GetFiles(_dir, "sessions.db.broken-*"));
        Assert.Matches(@"sessions\.db\.broken-\d{8}-\d{6}$", moved);
        Assert.StartsWith("this is definitely", File.ReadAllText(moved));

        await store.SaveLapAsync(Lap(), _ct);
        Assert.Single(await store.GetSessionsAsync(_ct));
    }

    [Fact]
    public async Task Corrupt_recovery_moves_wal_and_shm_next_to_the_broken_file()
    {
        File.WriteAllText(DbPath, "garbage garbage garbage " + new string('x', 500));
        File.WriteAllText(DbPath + "-wal", "wal-bytes");
        File.WriteAllText(DbPath + "-shm", "shm-bytes");

        await using var store = NewStore();
        await store.InitializeAsync();

        var moved = Assert.Single(Directory.GetFiles(_dir, "sessions.db.broken-*"), f => !f.EndsWith("-wal") && !f.EndsWith("-shm"));
        Assert.Equal("wal-bytes", File.ReadAllText(moved + "-wal"));
        Assert.Equal("shm-bytes", File.ReadAllText(moved + "-shm"));
        await store.SaveLapAsync(Lap(), _ct);
    }

    [Fact]
    public async Task Locked_database_is_not_moved_aside_and_store_is_unavailable()
    {
        await using (var seed = NewStore()) { await seed.SaveLapAsync(Lap(), _ct); }
        SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(DbPath);
        using (new FileStream(DbPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await using var store = NewStore();
            await store.InitializeAsync();
            Assert.False(string.IsNullOrEmpty(store.LastError));
            Assert.Equal(TelemetryStoreProblem.Unavailable, store.Problem);
            Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveLapAsync(Lap(), _ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetSessionsAsync(_ct));
        }
        Assert.Equal(before, File.ReadAllBytes(DbPath));
        await using var again = NewStore();
        await again.InitializeAsync();
        Assert.Null(again.LastError);
        Assert.Single(await again.GetSessionsAsync(_ct));
    }

    [Fact]
    public async Task Higher_schema_version_is_left_untouched_and_store_is_unavailable()
    {
        await using (var seed = NewStore()) { await seed.SaveLapAsync(Lap(), _ct); }
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE schema_version SET version = 99";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(DbPath);

        await using var store = NewStore();
        await store.InitializeAsync();

        Assert.Contains("99", store.LastError);
        Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveLapAsync(Lap(), _ct));
        Assert.Equal(before, File.ReadAllBytes(DbPath));
    }

    [Fact]
    public async Task Failed_side_file_move_rolls_back_and_leaves_everything_in_place()
    {
        var garbage = "garbage garbage garbage " + new string('x', 500);
        File.WriteAllText(DbPath, garbage);
        File.WriteAllText(DbPath + "-wal", "wal-bytes");
        File.WriteAllText(DbPath + "-shm", "shm-bytes");

        SqliteTelemetryStore store;
        using (new FileStream(DbPath + "-shm", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store = NewStore();
            await store.InitializeAsync();
        }
        await using (store)
        {
            Assert.False(string.IsNullOrEmpty(store.LastError));
            Assert.Equal(TelemetryStoreProblem.Unavailable, store.Problem);
            Assert.Equal(garbage, File.ReadAllText(DbPath));
            Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
            Assert.Equal("wal-bytes", File.ReadAllText(DbPath + "-wal"));
            Assert.Empty(Directory.GetFiles(_dir, "*.precopy"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveLapAsync(Lap(), _ct));
        }
    }

    [Fact]
    public async Task Newer_database_not_in_WAL_and_missing_tables_stays_byte_identical()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE; CREATE TABLE schema_version(version INTEGER NOT NULL); INSERT INTO schema_version VALUES (7);";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(DbPath);

        await using var store = NewStore();
        await store.InitializeAsync();

        Assert.Contains("7", store.LastError);
        Assert.Equal(before, File.ReadAllBytes(DbPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
        Assert.False(File.Exists(DbPath + "-wal"));
    }

    [Fact]
    public async Task Malformed_schema_version_is_unsupported_not_a_crash()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE schema_version(version); INSERT INTO schema_version VALUES ('abc');";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(DbPath);
        await using var store = NewStore();
        await store.InitializeAsync();
        Assert.False(string.IsNullOrEmpty(store.LastError));
        Assert.Equal(before, File.ReadAllBytes(DbPath));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetSessionsAsync(_ct));
    }

    [Fact]
    public async Task Lap_time_above_24_hours_is_rejected()
    {
        await using var store = NewStore();
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveLapAsync(Lap(time: 86_401), _ct));
        await store.SaveLapAsync(Lap(time: 86_400), _ct);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(long.MaxValue)]
    public async Task Out_of_range_SessionStartUnix_is_stored_with_fallback_start(long start)
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(Key(start: start)), _ct);
        Assert.Equal(_clock.UtcNow, Assert.Single(await store.GetSessionsAsync(_ct)).StartedAt);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    public async Task Invalid_lap_times_are_rejected(double time)
    {
        await using var store = NewStore();
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveLapAsync(Lap(time: time), _ct));
        Assert.Empty(await store.GetSessionsAsync(_ct));
    }

    [Fact]
    public async Task Write_failure_throws_and_sets_LastError()
    {
        await using (var seed = NewStore()) { await seed.SaveLapAsync(Lap(), _ct); }
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.ReadOnly);
        try
        {
            await using var store = NewStore();
            Assert.Null(store.LastError);
            await Assert.ThrowsAsync<SqliteException>(() => store.SaveLapAsync(Lap(number: 2), _ct));
            Assert.False(string.IsNullOrEmpty(store.LastError));
            Assert.Equal(TelemetryStoreProblem.WriteFailed, store.Problem);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Concurrent_reads_while_writing_do_not_fail()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(), _ct);
        var writer = Task.Run(async () =>
        {
            for (var n = 2; n < 40; n++) await store.SaveLapAsync(Lap(number: n, time: 90 + n), _ct);
        });
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 40; i++) await store.GetSessionsAsync(_ct);
        }));
        await Task.WhenAll(readers.Append(writer));
        Assert.Equal(39, (await store.GetSessionsAsync(_ct)).Single().LapCount);
    }

    // ---------------------------------------------------------------- schema v3 (S2)

    private const string V2Schema = """
        PRAGMA journal_mode=WAL;
        CREATE TABLE schema_version (version INTEGER NOT NULL);
        INSERT INTO schema_version VALUES (2);
        CREATE TABLE sessions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
            session_type TEXT NOT NULL, driver TEXT NOT NULL,
            started_at INTEGER NOT NULL, last_lap_at INTEGER NOT NULL, last_start_unix INTEGER);
        CREATE INDEX ix_sessions_key ON sessions(game, track, car, last_lap_at);
        CREATE TABLE laps (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            session_id INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
            number INTEGER NOT NULL, time_ms INTEGER NOT NULL,
            valid INTEGER NOT NULL, pit INTEGER NOT NULL, coverage REAL NOT NULL,
            recorded_at INTEGER NOT NULL, points BLOB NOT NULL, partial INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_laps_session ON laps(session_id, id);
        CREATE TABLE track_cars (
            game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
            length_m REAL, corners TEXT, record_lap_id INTEGER,
            PRIMARY KEY (game, track, car));
        CREATE TABLE "references" (
            game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
            kind TEXT NOT NULL, lap_id INTEGER,
            PRIMARY KEY (game, track, car));
        """;

    private void ExecRaw(string sql, params (string Name, object Value)[] args)
    {
        using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private void SeedV2WithThreeLaps()
    {
        ExecRaw(V2Schema);
        ExecRaw("""
            INSERT INTO sessions(game, track, car, session_type, driver, started_at, last_lap_at, last_start_unix)
            VALUES ('AC', 'Monza', 'GT3', 'Practice', 'Bart', 1000000, 1000000, 1000);
            INSERT INTO laps(session_id, number, time_ms, valid, pit, coverage, recorded_at, points, partial) VALUES
                (1, 1, 91000, 1, 0, 0.9, 1000000, $pts, 0),
                (1, 2, 89500, 1, 0, 0.9, 1000000, $pts, 0),
                (1, 3, 90200, 0, 0, 0.9, 1000000, $pts, 0);
            INSERT INTO track_cars(game, track, car, record_lap_id) VALUES ('AC', 'Monza', 'GT3', 2);
            INSERT INTO "references"(game, track, car, kind, lap_id) VALUES ('AC', 'Monza', 'GT3', 'lap', 3);
            """, ("$pts", LapPointsCodec.Encode(Lap().Points)));
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task Migration_from_v2_keeps_player_laps_and_makes_a_backup()
    {
        SeedV2WithThreeLaps();

        await using var store = NewStore();
        var s = Assert.Single(await store.GetSessionsAsync(_ct));

        Assert.Equal(TelemetryStoreProblem.None, store.Problem);
        var laps = await store.GetLapsAsync(s.Id, _ct);
        Assert.Equal(new[] { 1, 2, 3 }, laps.Select(l => l.Number));
        Assert.All(laps, l => Assert.Equal(SectorTimes.Empty, l.Sectors));
        Assert.Equal(2, (await store.GetRecordAsync("AC", "Monza", "GT3", _ct))!.Number);
        Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, 3), await store.GetReferenceAsync("AC", "Monza", "GT3", _ct));
        Assert.Empty(await store.GetDriversAsync(s.Id, _ct));
        Assert.True(File.Exists(DbPath + ".v2.bak"));
        using var bak = new SqliteConnection($"Data Source={DbPath}.v2.bak;Pooling=False");
        bak.Open();
        using var cmd = bak.CreateCommand();
        cmd.CommandText = "SELECT (SELECT version FROM schema_version) * 10 + (SELECT COUNT(*) FROM laps)";
        Assert.Equal(23L, cmd.ExecuteScalar());   // the copy is the v2 database with its 3 laps
    }

    [Fact]
    public async Task Backup_is_made_once()
    {
        SeedV2WithThreeLaps();
        File.WriteAllText(DbPath + ".v2.bak", "an older copy");

        await using (var store = NewStore()) await store.InitializeAsync();
        await using (var again = NewStore()) await again.SaveLapAsync(Lap(number: 4), _ct);

        Assert.Equal("an older copy", File.ReadAllText(DbPath + ".v2.bak"));
    }

    [Fact]
    public async Task Failed_migration_leaves_the_file_and_reports_it()
    {
        ExecRaw("""
            PRAGMA journal_mode=WAL;
            CREATE TABLE schema_version (version INTEGER NOT NULL);
            INSERT INTO schema_version VALUES (2);
            CREATE TABLE laps (id INTEGER PRIMARY KEY);
            """);
        SqliteConnection.ClearAllPools();
        var before = File.ReadAllBytes(DbPath);

        await using var store = NewStore();
        await store.InitializeAsync();

        Assert.Equal(TelemetryStoreProblem.MigrationFailed, store.Problem);
        Assert.False(string.IsNullOrEmpty(store.LastError));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveLapAsync(Lap(), _ct));
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, File.ReadAllBytes(DbPath));
        Assert.Empty(Directory.GetFiles(_dir, "*.broken-*"));
    }

    [Fact]
    public async Task Player_lap_sectors_round_trip()
    {
        await using var store = NewStore();
        var id = await store.SaveLapAsync(Lap(time: 62.441) with { Sectors = new SectorTimes(23.607, 18.897, 19.937) }, _ct);
        var noSectors = await store.SaveLapAsync(Lap(number: 2), _ct);

        Assert.Equal(new SectorTimes(23.607, 18.897, 19.937), (await store.GetLapAsync(id, _ct))!.Sectors);
        Assert.Equal(SectorTimes.Empty, (await store.GetLapAsync(noSectors, _ct))!.Sectors);
    }

    private static DriverState Rival(string key = "Kowalski#7", string name = "Jan Kowalski")
        => new() { Key = key, Name = name, Number = "7", Car = "BMW M4 GT3", CarClass = "GT3" };

    private static FieldLap RivalLap(
        DriverState? driver = null, int number = 1, double? time = 91.5, SectorTimes? sectors = null,
        bool? valid = true, FieldLapFlags flags = FieldLapFlags.None, IReadOnlyList<FieldSample>? path = null)
        => new(Key(), driver ?? Rival(), number, time, sectors ?? new SectorTimes(30.1, 30.2, 31.2), valid, flags, path ?? []);

    [Fact]
    public async Task Field_laps_are_saved_under_the_player_session_and_drivers_upserted()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(), _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));

        await store.SaveFieldLapsAsync(
            [RivalLap(number: 1), RivalLap(Rival("Nowak#3", "Anna Nowak"), 1, null, SectorTimes.Empty, null, FieldLapFlags.OutLap)], _ct);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await store.SaveFieldLapsAsync([RivalLap(Rival() with { Car = "BMW M4 GT3 Evo" }, number: 2, time: 90.25, valid: false)], _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        Assert.Equal(1, s.LapCount);   // the player's laps only
        var drivers = await store.GetDriversAsync(s.Id, _ct);
        Assert.Equal(2, drivers.Count);
        var kowalski = Assert.Single(drivers, d => d.Key == "Kowalski#7");
        Assert.Equal(("Jan Kowalski", "7", "BMW M4 GT3 Evo", "GT3"), (kowalski.Name, kowalski.Number, kowalski.Car, kowalski.CarClass));

        var laps = await store.GetFieldLapsAsync(kowalski.Id, _ct);
        Assert.Equal(new[] { 1, 2 }, laps.Select(l => l.Number));
        Assert.Equal(91.5, laps[0].LapTimeSeconds);
        Assert.Equal(new SectorTimes(30.1, 30.2, 31.2), laps[0].Sectors);
        Assert.True(laps[0].Valid);
        Assert.Equal((90.25, false), (laps[1].LapTimeSeconds!.Value, laps[1].Valid!.Value));
        Assert.Equal(_clock.UtcNow, laps[1].RecordedAt);

        var nowak = Assert.Single(await store.GetFieldLapsAsync(drivers.Single(d => d.Key == "Nowak#3").Id, _ct));
        Assert.Null(nowak.LapTimeSeconds);
        Assert.Null(nowak.Valid);
        Assert.Equal(SectorTimes.Empty, nowak.Sectors);
        Assert.Equal(FieldLapFlags.OutLap, nowak.Flags);
    }

    [Fact]
    public async Task Field_lap_path_round_trips()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(), _ct);   // only sessions with player laps are listed
        var path = Enumerable.Range(0, 120).Select(i => new FieldSample(i * 40f, i * 0.75f, i, -i, i == 5 ? float.NaN : 50f)).ToList();
        await store.SaveFieldLapsAsync([RivalLap(path: path)], _ct);

        var s = Assert.Single(await store.GetSessionsAsync(_ct));
        var lap = Assert.Single(await store.GetFieldLapsAsync(Assert.Single(await store.GetDriversAsync(s.Id, _ct)).Id, _ct));
        var back = await store.GetFieldPathAsync(lap.Id, _ct);

        Assert.Equal(120, back.Count);
        Assert.Equal(path[7], back[7]);
        Assert.True(float.IsNaN(back[5].SpeedMs));
        Assert.Empty(await store.GetFieldPathAsync(lap.Id + 99, _ct));
    }

    [Fact]
    public async Task Old_field_data_is_deleted_and_player_laps_kept()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(), _ct);
        await store.SaveFieldLapsAsync([RivalLap(number: 1), RivalLap(number: 2), RivalLap(Rival("Nowak#3", "Anna Nowak"))], _ct);
        _clock.Advance(TimeSpan.FromDays(10));
        await store.SaveFieldLapsAsync([RivalLap(number: 3)], _ct);
        _clock.Advance(TimeSpan.FromDays(1));

        var deleted = await store.DeleteFieldDataOlderThanAsync(TimeSpan.FromDays(7), _ct);

        Assert.Equal(3, deleted);
        var sessions = await store.GetSessionsAsync(_ct);
        Assert.Equal(1, sessions.Sum(x => x.LapCount));   // the player's lap stays
        var drivers = (await Task.WhenAll(sessions.Select(x => store.GetDriversAsync(x.Id, _ct)))).SelectMany(d => d).ToList();
        var driver = Assert.Single(drivers);   // Nowak had no laps left
        Assert.Equal("Kowalski#7", driver.Key);
        Assert.Equal(3, Assert.Single(await store.GetFieldLapsAsync(driver.Id, _ct)).Number);
    }

    private long Scalar(string sql)
    {
        using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public async Task Sessions_with_only_rival_laps_are_not_listed()
    {
        // Final review: the player sat in the garage through qualifying while the AI drove.
        await using var store = NewStore();
        await store.SaveFieldLapsAsync([RivalLap() with { Session = Key(type: "Qualify") }], _ct);
        await store.SaveLapAsync(Lap(), _ct);

        Assert.Equal("Practice", Assert.Single(await store.GetSessionsAsync(_ct)).SessionType);
    }

    [Fact]
    public async Task Deleting_rival_data_removes_sessions_left_empty()
    {
        await using var store = NewStore();
        await store.SaveLapAsync(Lap(), _ct);
        await store.SaveFieldLapsAsync([RivalLap(), RivalLap() with { Session = Key(type: "Qualify") }], _ct);
        _clock.Advance(TimeSpan.FromDays(10));

        await store.DeleteFieldDataOlderThanAsync(TimeSpan.FromDays(7), _ct);

        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM sessions WHERE session_type = 'Qualify'"));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM sessions WHERE session_type = 'Practice'"));   // has the player's lap
    }

    [Fact]
    public async Task A_rival_save_does_not_hide_a_failed_player_save()
    {
        // Final review: rival batches succeed every 2 s; they must not turn a failed player save back to "OK".
        await using (var seed = NewStore()) { await seed.SaveLapAsync(Lap(), _ct); }
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.ReadOnly);
        await using var store = NewStore();
        try
        {
            await Assert.ThrowsAsync<SqliteException>(() => store.SaveLapAsync(Lap(number: 2), _ct));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.Normal);
        }

        await store.SaveFieldLapsAsync([RivalLap()], _ct);
        Assert.Equal(TelemetryStoreProblem.WriteFailed, store.Problem);

        await store.SaveLapAsync(Lap(number: 3), _ct);
        Assert.Equal(TelemetryStoreProblem.None, store.Problem);
    }

    // ---------------------------------------------------------------- S3a: rival laps of a track

    [Fact]
    public async Task Track_field_laps_come_from_every_session_of_the_track_fastest_first()
    {
        await using var store = NewStore();
        await store.SaveFieldLapsAsync(
        [
            RivalLap(number: 1, time: 92),
            RivalLap(number: 2, time: 90.5),
            RivalLap(number: 3, time: 89, flags: FieldLapFlags.Partial),
            RivalLap(number: 4, time: null),
        ], _ct);
        _clock.Advance(TimeSpan.FromDays(1));
        await store.SaveFieldLapsAsync([RivalLap(Rival("Nowak#3", "Anna Nowak"), number: 5, time: 91) with { Session = Key(start: 9000) }], _ct);
        await store.SaveFieldLapsAsync([RivalLap(number: 6, time: 80) with { Session = Key(track: "Spa") }], _ct);

        var laps = await store.GetTrackFieldLapsAsync("AC", "Monza", _ct);

        Assert.Equal(new[] { 90.5, 91, 92 }, laps.Select(l => l.Lap.LapTimeSeconds!.Value));
        Assert.Equal(["Jan Kowalski", "Anna Nowak", "Jan Kowalski"], laps.Select(l => l.Driver.Name));
        Assert.Equal("BMW M4 GT3", laps[0].Driver.Car);
        Assert.NotEqual(laps[0].Driver.SessionId, laps[1].Driver.SessionId);
    }

    [Fact]
    public async Task Track_field_laps_are_capped()
    {
        await using var store = NewStore();
        // 26 drivers × 20 laps = 520 laps, within the per-driver cap: the overall cap applies.
        await store.SaveFieldLapsAsync([.. Enumerable.Range(1, 520).Select(n => RivalLap(Rival($"K{n % 26}#1", $"Driver {n % 26}"), n, 90 + n / 1000.0))], _ct);

        var laps = await store.GetTrackFieldLapsAsync("AC", "Monza", _ct);

        Assert.Equal(SqliteTelemetryStore.TrackFieldLapCap, laps.Count);
        Assert.Equal(1, laps[0].Lap.Number);
    }

    [Fact]
    public async Task Track_field_laps_keep_slower_drivers_and_skip_pit_laps()
    {
        // Review: 500 laps of the fastest cars filled the cap before the catalog filtered car and pit laps.
        await using var store = NewStore();
        await store.SaveFieldLapsAsync([.. Enumerable.Range(1, 520).Select(n => RivalLap(number: n, time: 80 + n / 1000.0))], _ct);
        await store.SaveFieldLapsAsync(
        [
            RivalLap(Rival("Nowak#3", "Anna Nowak"), 1, 95),
            RivalLap(Rival("Nowak#3", "Anna Nowak"), 2, 90, flags: FieldLapFlags.InLap),
            RivalLap(Rival("Nowak#3", "Anna Nowak"), 3, 91, flags: FieldLapFlags.OutLap),
        ], _ct);

        var laps = await store.GetTrackFieldLapsAsync("AC", "Monza", _ct);

        Assert.Equal(SqliteTelemetryStore.TrackFieldLapsPerDriver, laps.Count(l => l.Driver.Name == "Jan Kowalski"));
        Assert.Equal([95.0], laps.Where(l => l.Driver.Name == "Anna Nowak").Select(l => l.Lap.LapTimeSeconds!.Value));
    }
    // ---------------------------------------------------------------- schema v4 (S3b)

    private static TrackModel Model(int laps) => new(2400,
        new TrackGeometry([new TrackPoint(0, 1, 2), new TrackPoint(1200, 3, 4)], [new EdgePoint(0, 0), new EdgePoint(1, 1)],
            [new EdgePoint(2, 2), new EdgePoint(3, 3)], 2400, TrackGeometrySource.Laps),
        laps, new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Track_model_roundtrips_and_is_replaced()
    {
        await using var store = NewStore();
        Assert.Null(await store.GetTrackModelAsync("LMU", "Spa", _ct));

        await store.SaveTrackModelAsync("LMU", "Spa", Model(3), _ct);
        await store.SaveTrackModelAsync("LMU", "Spa", Model(5), _ct);

        var back = await store.GetTrackModelAsync("LMU", "Spa", _ct);
        Assert.NotNull(back);
        Assert.Equal(5, back!.LapsUsed);
        Assert.Equal(2400, back.Length);
        Assert.Equal(Model(5).Corridor.Line, back.Corridor.Line);
        Assert.Equal(Model(5).UpdatedAt, back.UpdatedAt);
        Assert.Null(await store.GetTrackModelAsync("LMU", "Monza", _ct));
    }

    [Fact]
    public async Task V3_database_migrates_to_v4_with_a_backup()
    {
        await using (var v3 = NewStore()) await v3.SaveLapAsync(Lap(), _ct);
        ExecRaw("DROP TABLE track_models; UPDATE schema_version SET version = 3;");
        SqliteConnection.ClearAllPools();

        await using var store = NewStore();
        var s = Assert.Single(await store.GetSessionsAsync(_ct));

        Assert.Equal(TelemetryStoreProblem.None, store.Problem);
        Assert.Single(await store.GetLapsAsync(s.Id, _ct));
        Assert.True(File.Exists(DbPath + ".v3.bak"));
        await store.SaveTrackModelAsync("AC", "Monza", Model(3), _ct);
        Assert.NotNull(await store.GetTrackModelAsync("AC", "Monza", _ct));
    }
}
