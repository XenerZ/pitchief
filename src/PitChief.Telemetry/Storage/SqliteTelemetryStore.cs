using System.Data;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Track;

namespace PitChief.Telemetry.Storage;

/// <summary>
/// SQLite telemetry store. Concurrency model: one short-lived connection per operation (Pooling=False, so the file is
/// never held open between calls); WAL lets the UI read while the service writes; writes are serialised by a semaphore.
/// </summary>
public sealed class SqliteTelemetryStore : ITelemetryStore, IAsyncDisposable
{
    /// <summary>
    /// 2: sessions.last_start_unix (ruling R12), laps.partial. 3: player lap sectors, rivals (drivers, field_laps).
    /// Older databases are copied to <c>sessions.db.v{n}.bak</c> once, then migrated in place in one transaction.
    /// </summary>
    public const int SchemaVersion = 4;
    public const int RetainedLaps = 60;

    /// <summary>Most rival laps <see cref="GetTrackFieldLapsAsync"/> returns.</summary>
    public const int TrackFieldLapCap = 500;

    /// <summary>Most laps of one driver (by name) <see cref="GetTrackFieldLapsAsync"/> returns.</summary>
    public const int TrackFieldLapsPerDriver = 20;
    private const string UnknownSessionType = "Unknown";

    // Shared "best lap" rule (R4): a valid lap beats any invalid one, then fastest; pit laps are filtered by callers.
    private const string BestOrder = "ORDER BY (valid = 1) DESC, time_ms ASC, id ASC LIMIT 1";
    private const string LapColumns = "id, session_id, number, time_ms, valid, pit, coverage, recorded_at, partial, s1_ms, s2_ms, s3_ms";

    // Laps that can be a best lap / record / reference: not a pit lap and not the partial first lap.
    private const string Eligible = "pit = 0 AND partial = 0";

    private readonly string _path;
    private readonly IClock _clock;
    private readonly ILogger? _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly string _connectionString;
    private readonly Lazy<Task> _init;
    private string? _recoveryError;
    private string? _writeError;

    // Rival writes keep their own error: their frequent successes must not hide a failed player write.
    private string? _fieldWriteError;
    private string? _unavailableError;
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private sealed class UnsupportedSchemaException(string message) : Exception(message);

    private sealed class MigrationFailedException(string message, Exception inner) : Exception(message, inner);

    private bool _migrationFailed;

    /// <summary>Cheap: no file access. The database is opened, validated or recovered on a pool thread by the first operation (or <see cref="InitializeAsync"/>).</summary>
    public SqliteTelemetryStore(string databasePath, IClock clock, ILogger<SqliteTelemetryStore>? logger = null)
    {
        _path = databasePath;
        _clock = clock;
        _logger = logger;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true,
        }.ToString();
        _init = new Lazy<Task>(() => Task.Run(Initialize), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public TelemetryStoreProblem Problem
        => Volatile.Read(ref _migrationFailed) ? TelemetryStoreProblem.MigrationFailed
            : Volatile.Read(ref _unavailableError) is not null ? TelemetryStoreProblem.Unavailable
            : Volatile.Read(ref _writeError) is not null || Volatile.Read(ref _fieldWriteError) is not null ? TelemetryStoreProblem.WriteFailed
            : Volatile.Read(ref _recoveryError) is not null ? TelemetryStoreProblem.Recovered
            : TelemetryStoreProblem.None;

    public string? LastError => Volatile.Read(ref _unavailableError) ?? Volatile.Read(ref _writeError) ?? Volatile.Read(ref _fieldWriteError) ?? Volatile.Read(ref _recoveryError);

    /// <summary>Opens (creates, migrates or recovers) the database off the caller's thread. Idempotent; never throws.</summary>
    public Task InitializeAsync() => _init.Value;

    public ValueTask DisposeAsync()
    {
        _writeLock.Dispose();
        return ValueTask.CompletedTask;
    }

    // ---------------------------------------------------------------- init / recovery

    /// <summary>Runs once on a pool thread; every outcome ends in a status (<see cref="Problem"/>), nothing escapes.</summary>
    private void Initialize()
    {
        try
        {
            InitializeCore();
        }
        catch (Exception ex)
        {
            SetUnavailable($"Telemetry database is unavailable: {ex.Message}", ex);
        }

        if (Volatile.Read(ref _recoveryError) is { } recovered && Volatile.Read(ref _unavailableError) is null)
            _logger?.LogWarning("{Problem}", recovered);
    }

    private void InitializeCore()
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            CopySideFiles();
            CreateOrValidateSchema();
        }
        catch (Exception ex) when (IsCorruption(ex))
        {
            Recover(ex);
        }
        catch (UnsupportedSchemaException ex)
        {
            // Newer database opened by an older build: never touch the file.
            SetUnavailable(ex.Message, null);
        }
        catch (MigrationFailedException ex)
        {
            // The migration transaction was rolled back: the file is as it was; nothing is written this run.
            Volatile.Write(ref _migrationFailed, true);
            SetUnavailable(ex.Message, ex.InnerException);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            // Busy/locked/read-only/cannot-open/IO/disk-full are not corruption: leave the file alone.
            SetUnavailable($"Telemetry database is unavailable: {ex.Message}", ex);
        }
        finally
        {
            DeleteSideFileCopies();
        }
    }

    /// <summary>The raw text goes to the log (and <see cref="LastError"/>); the UI shows only <see cref="Problem"/>.</summary>
    private void SetUnavailable(string message, Exception? cause)
    {
        Volatile.Write(ref _unavailableError, message);
        _logger?.LogError(cause, "{Problem}", message);
    }

    private static bool IsCorruption(Exception ex)
        => ex is InvalidDataException
           || ex is SqliteException { SqliteErrorCode: SqliteCorrupt or SqliteNotADatabase };

    private static readonly string[] SideSuffixes = ["-wal", "-shm"];
    private const string PreCopySuffix = ".precopy";

    private void Recover(Exception cause)
    {
        var moved = new List<(string From, string To)>();
        try
        {
            var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss");
            var broken = $"{_path}.broken-{stamp}";
            var n = 1;
            while (File.Exists(broken)) broken = $"{_path}.broken-{stamp}-{n++}";

            // Side files first, main file last: if anything fails, roll back so nothing is half-recovered.
            foreach (var suffix in SideSuffixes)
            {
                var live = _path + suffix;
                var pre = live + PreCopySuffix;
                if (File.Exists(live))
                {
                    File.Move(live, broken + suffix);
                    moved.Add((live, broken + suffix));
                    if (File.Exists(pre)) File.Delete(pre);
                }
                else if (File.Exists(pre))
                {
                    // SQLite discarded the side file while opening the broken db; restore it from the pre-open copy.
                    File.Move(pre, broken + suffix);
                    moved.Add((pre, broken + suffix));
                }
            }
            File.Move(_path, broken);

            _recoveryError = $"Telemetry database was unreadable ({cause.Message}); moved to {Path.GetFileName(broken)} and recreated.";
            CreateOrValidateSchema();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or UnsupportedSchemaException)
        {
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                try { File.Move(moved[i].To, moved[i].From); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException) { }
            }
            SetUnavailable($"Telemetry database recovery failed: {ex.Message}", ex);
        }
    }

    /// <summary>Copies existing -wal/-shm to temporary files (not memory) so recovery can preserve them.</summary>
    private void CopySideFiles()
    {
        foreach (var suffix in SideSuffixes)
        {
            try
            {
                if (File.Exists(_path + suffix)) File.Copy(_path + suffix, _path + suffix + PreCopySuffix, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* continue without preservation */ }
        }
    }

    private void DeleteSideFileCopies()
    {
        foreach (var suffix in SideSuffixes)
        {
            try { File.Delete(_path + suffix + PreCopySuffix); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Waits for the one-time initialization, then fails fast while the database is unavailable.</summary>
    private async Task EnsureAvailableAsync(CancellationToken ct)
    {
        await _init.Value.WaitAsync(ct).ConfigureAwait(false);
        if (Volatile.Read(ref _unavailableError) is { } e)
            throw new InvalidOperationException($"Telemetry store is unavailable. {e}");
    }

    private static DateTimeOffset StartedAt(long unixSeconds, DateTimeOffset fallback)
        => unixSeconds is > 0 and <= 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds)
            : fallback;

    private void CreateOrValidateSchema()
    {
        using var c = new SqliteConnection(_connectionString);
        c.Open();
        Exec(c, "PRAGMA busy_timeout=5000");

        // Version check first: a newer database must not be altered (no WAL switch, no DDL) by this older build.
        long? existingVersion = null;
        using (var probe = c.CreateCommand())
        {
            probe.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'";
            if (probe.ExecuteScalar() is not null)
            {
                probe.CommandText = "SELECT version FROM schema_version";
                var v = probe.ExecuteScalar();
                if (v is not null)
                {
                    if (v is long l) existingVersion = l;
                    else throw new UnsupportedSchemaException($"Telemetry database has an unreadable schema version ('{v}'); file left untouched.");
                }
            }
        }
        if (existingVersion is { } ev && (ev < 1 || ev > SchemaVersion))
            throw new UnsupportedSchemaException($"Telemetry database has unsupported schema version {ev} (this build supports {SchemaVersion}); file left untouched.");

        // Older database: copy it, then upgrade it before anything else touches it (no WAL switch, no DDL outside the
        // migration transaction), so a failed upgrade leaves the file exactly as it was.
        if (existingVersion is { } old && old < SchemaVersion)
        {
            BackUp(c, old);
            Migrate(c);
        }

        Exec(c, "PRAGMA journal_mode=WAL");
        Exec(c, Schema);

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT version FROM schema_version";
            if (cmd.ExecuteScalar() is null)
            {
                using var ins = c.CreateCommand();
                ins.CommandText = "INSERT INTO schema_version(version) VALUES ($v)";
                ins.Parameters.AddWithValue("$v", SchemaVersion);
                ins.ExecuteNonQuery();
            }
        }

        using var check = c.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (!"ok".Equals(check.ExecuteScalar() as string, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Integrity check failed.");
    }

    // IF NOT EXISTS throughout: a no-op on a current database, the new tables on a migrated one.
    private const string Schema = """
            CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS sessions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                session_type TEXT NOT NULL, driver TEXT NOT NULL,
                started_at INTEGER NOT NULL, last_lap_at INTEGER NOT NULL, last_start_unix INTEGER);
            CREATE INDEX IF NOT EXISTS ix_sessions_key ON sessions(game, track, car, last_lap_at);
            CREATE TABLE IF NOT EXISTS laps (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                number INTEGER NOT NULL, time_ms INTEGER NOT NULL,
                valid INTEGER NOT NULL, pit INTEGER NOT NULL, coverage REAL NOT NULL,
                recorded_at INTEGER NOT NULL, points BLOB NOT NULL, partial INTEGER NOT NULL DEFAULT 0,
                s1_ms INTEGER, s2_ms INTEGER, s3_ms INTEGER);
            CREATE INDEX IF NOT EXISTS ix_laps_session ON laps(session_id, id);
            CREATE TABLE IF NOT EXISTS track_cars (
                game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                length_m REAL, corners TEXT, record_lap_id INTEGER,
                PRIMARY KEY (game, track, car));
            CREATE TABLE IF NOT EXISTS track_models (
                game TEXT NOT NULL, track TEXT NOT NULL, length_m REAL NOT NULL, edges BLOB NOT NULL,
                laps_used INTEGER NOT NULL, updated_at INTEGER NOT NULL,
                PRIMARY KEY (game, track));
            CREATE TABLE IF NOT EXISTS "references" (
                game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                kind TEXT NOT NULL, lap_id INTEGER,
                PRIMARY KEY (game, track, car));
            CREATE TABLE IF NOT EXISTS drivers (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id INTEGER NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
                driver_key TEXT NOT NULL, name TEXT NOT NULL, number TEXT, car TEXT, car_class TEXT,
                UNIQUE (session_id, driver_key));
            CREATE TABLE IF NOT EXISTS field_laps (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                driver_id INTEGER NOT NULL REFERENCES drivers(id) ON DELETE CASCADE,
                number INTEGER NOT NULL, time_ms INTEGER, s1_ms INTEGER, s2_ms INTEGER, s3_ms INTEGER,
                valid INTEGER, flags INTEGER NOT NULL, recorded_at INTEGER NOT NULL, path BLOB);
            CREATE INDEX IF NOT EXISTS ix_field_laps_driver ON field_laps(driver_id, number);
            CREATE INDEX IF NOT EXISTS ix_field_laps_recorded ON field_laps(recorded_at);
            """;

    /// <summary>
    /// Copies the database to <c>sessions.db.v{version}.bak</c> (SQLite backup: consistent, WAL included) unless that copy
    /// already exists; through a temporary file, so a failed copy never passes for a finished one.
    /// </summary>
    private void BackUp(SqliteConnection c, long version)
    {
        var bak = $"{_path}.v{version}.bak";
        if (File.Exists(bak)) return;
        var tmp = bak + ".tmp";
        try
        {
            using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tmp, Pooling = false }.ToString()))
            {
                dest.Open();
                c.BackupDatabase(dest);
            }
            File.Move(tmp, bak);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw new MigrationFailedException($"Telemetry database v{version} could not be backed up before the upgrade: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Older schema to the current one in one transaction (new tables, new columns, version). Column-based, so it is
    /// idempotent: a column that already exists is left alone. On failure the transaction is rolled back.
    /// </summary>
    private static void Migrate(SqliteConnection c)
    {
        try
        {
            using var tx = c.BeginTransaction();
            using (var ddl = Cmd(c, tx, Schema)) ddl.ExecuteNonQuery();
            AddColumnIfMissing(c, tx, "sessions", "last_start_unix", "INTEGER");
            AddColumnIfMissing(c, tx, "laps", "partial", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(c, tx, "laps", "s1_ms", "INTEGER");
            AddColumnIfMissing(c, tx, "laps", "s2_ms", "INTEGER");
            AddColumnIfMissing(c, tx, "laps", "s3_ms", "INTEGER");
            using (var ver = Cmd(c, tx, "UPDATE schema_version SET version = $v"))
            {
                ver.Parameters.AddWithValue("$v", SchemaVersion);
                ver.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch (SqliteException ex) when (!IsCorruption(ex))
        {
            throw new MigrationFailedException($"Telemetry database upgrade to v{SchemaVersion} failed; file left as it was: {ex.Message}", ex);
        }
    }

    private static void AddColumnIfMissing(SqliteConnection c, SqliteTransaction tx, string table, string column, string definition)
    {
        using var info = c.CreateCommand();
        info.Transaction = tx;
        info.CommandText = $"SELECT 1 FROM pragma_table_info('{table}') WHERE name = '{column}'";
        if (info.ExecuteScalar() is not null) return;
        using var alter = c.CreateCommand();
        alter.Transaction = tx;
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        alter.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------- writes

    public async Task<long> SaveLapAsync(RecordedLap lap, CancellationToken ct)
    {
        await EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (!double.IsFinite(lap.LapTimeSeconds) || lap.LapTimeSeconds <= 0 || lap.LapTimeSeconds > 86_400)
            throw new ArgumentException($"Invalid lap time {lap.LapTimeSeconds}.", nameof(lap));
        var blob = LapPointsCodec.Encode(lap.Points);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var c = await OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = _clock.UtcNow;

            var sessionId = await ResolveSessionAsync(c, tx, lap.Session, now, ct).ConfigureAwait(false);

            long lapId;
            await using (var ins = Cmd(c, tx, """
                INSERT INTO laps(session_id, number, time_ms, valid, pit, coverage, recorded_at, points, partial, s1_ms, s2_ms, s3_ms)
                VALUES ($s, $n, $t, $v, $p, $cov, $at, $pts, $partial, $s1, $s2, $s3); SELECT last_insert_rowid();
                """))
            {
                ins.Parameters.AddWithValue("$s", sessionId);
                ins.Parameters.AddWithValue("$n", lap.Number);
                ins.Parameters.AddWithValue("$t", (long)Math.Round(lap.LapTimeSeconds * 1000.0));
                ins.Parameters.AddWithValue("$v", lap.Valid ? 1 : 0);
                ins.Parameters.AddWithValue("$p", lap.Pit ? 1 : 0);
                ins.Parameters.AddWithValue("$cov", lap.Coverage);
                ins.Parameters.AddWithValue("$partial", lap.Partial ? 1 : 0);
                ins.Parameters.AddWithValue("$at", now.ToUnixTimeMilliseconds());
                ins.Parameters.AddWithValue("$pts", blob);
                AddSectors(ins, lap.Sectors);
                lapId = (long)(await ins.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
            }

            await using (var upd = Cmd(c, tx, "UPDATE sessions SET last_lap_at = $at, last_start_unix = $start WHERE id = $s"))
            {
                upd.Parameters.AddWithValue("$at", now.ToUnixTimeMilliseconds());
                upd.Parameters.AddWithValue("$start", lap.Session.SessionStartUnix);
                upd.Parameters.AddWithValue("$s", sessionId);
                await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            var s = lap.Session;
            var recordId = await RecordIdAsync(c, tx, s.Game, s.Track, s.Car, ct).ConfigureAwait(false);
            await using (var rec = Cmd(c, tx, """
                INSERT INTO track_cars(game, track, car, record_lap_id) VALUES ($g, $t, $c, $r)
                ON CONFLICT(game, track, car) DO UPDATE SET record_lap_id = $r
                """))
            {
                AddKey(rec, s.Game, s.Track, s.Car);
                rec.Parameters.AddWithValue("$r", (object?)recordId ?? DBNull.Value);
                await rec.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await ApplyRetentionAsync(c, tx, sessionId, recordId, ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _writeError, null);
            return lapId;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            Volatile.Write(ref _writeError, ex.Message);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task<long> ResolveSessionAsync(
        SqliteConnection c, SqliteTransaction tx, SessionKey key, DateTimeOffset now, CancellationToken ct)
    {
        // The "NewSession" marker is never stored: it matches any typed session of the same game/track/car.
        // Candidate (R12): the session of the same CrewChief session (same SessionStartUnix) first, else the latest one.
        var marker = key.IsNewSessionMarker;
        var typeFilter = marker ? "" : "AND session_type = $type";
        StoredSession? last = null;
        await using (var cmd = Cmd(c, tx, $"""
            SELECT id, game, track, car, session_type, driver, started_at, last_lap_at, 0, NULL, last_start_unix FROM sessions
            WHERE game = $g AND track = $t AND car = $c {typeFilter}
            ORDER BY COALESCE(last_start_unix = $start, 0) DESC, last_lap_at DESC, id DESC LIMIT 1
            """))
        {
            AddKey(cmd, key.Game, key.Track, key.Car);
            if (!marker) cmd.Parameters.AddWithValue("$type", key.SessionType);
            cmd.Parameters.AddWithValue("$start", key.SessionStartUnix > 0 ? key.SessionStartUnix : DBNull.Value);
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false)) last = ReadSession(r);
        }

        if (last is not null && SessionContinuity.Continues(last, key, now))
            return last.Id;

        await using var ins = Cmd(c, tx, """
            INSERT INTO sessions(game, track, car, session_type, driver, started_at, last_lap_at, last_start_unix)
            VALUES ($g, $t, $c, $type, $d, $start, $at, $unix); SELECT last_insert_rowid();
            """);
        AddKey(ins, key.Game, key.Track, key.Car);
        ins.Parameters.AddWithValue("$type", marker ? UnknownSessionType : key.SessionType);
        ins.Parameters.AddWithValue("$d", key.Driver);
        ins.Parameters.AddWithValue("$start", StartedAt(key.SessionStartUnix, now).ToUnixTimeMilliseconds());
        ins.Parameters.AddWithValue("$at", now.ToUnixTimeMilliseconds());
        ins.Parameters.AddWithValue("$unix", key.SessionStartUnix);
        return (long)(await ins.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    private static async Task<long?> RecordIdAsync(
        SqliteConnection c, SqliteTransaction? tx, string game, string track, string car, CancellationToken ct)
    {
        await using var cmd = Cmd(c, tx, """
            SELECT l.id FROM laps l JOIN sessions s ON s.id = l.session_id
            WHERE s.game = $g AND s.track = $t AND s.car = $c AND l.pit = 0 AND l.partial = 0
            ORDER BY (l.valid = 1) DESC, l.time_ms ASC, l.id ASC LIMIT 1
            """);
        AddKey(cmd, game, track, car);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is null or DBNull ? null : (long)v;
    }

    private static async Task ApplyRetentionAsync(
        SqliteConnection c, SqliteTransaction tx, long sessionId, long? recordId, CancellationToken ct)
    {
        long? sessionBest;
        await using (var best = Cmd(c, tx, $"SELECT id FROM laps WHERE session_id = $s AND {Eligible} {BestOrder}"))
        {
            best.Parameters.AddWithValue("$s", sessionId);
            var v = await best.ExecuteScalarAsync(ct).ConfigureAwait(false);
            sessionBest = v is null or DBNull ? null : (long)v;
        }

        await using var del = Cmd(c, tx, """
            DELETE FROM laps
            WHERE session_id = $s
              AND id NOT IN (SELECT id FROM laps WHERE session_id = $s ORDER BY id DESC LIMIT $keep)
              AND id IS NOT $best AND id IS NOT $rec
              AND id NOT IN (SELECT lap_id FROM "references" WHERE lap_id IS NOT NULL)
            """);
        del.Parameters.AddWithValue("$s", sessionId);
        del.Parameters.AddWithValue("$keep", RetainedLaps);
        del.Parameters.AddWithValue("$best", (object?)sessionBest ?? DBNull.Value);
        del.Parameters.AddWithValue("$rec", (object?)recordId ?? DBNull.Value);
        await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public Task SaveTrackAsync(string game, string track, string car, double length, IReadOnlyList<Corner> corners, CancellationToken ct)
        => WriteAsync("""
            INSERT INTO track_cars(game, track, car, length_m, corners) VALUES ($g, $t, $c, $len, $json)
            ON CONFLICT(game, track, car) DO UPDATE SET length_m = $len, corners = $json
            """, cmd =>
        {
            AddKey(cmd, game, track, car);
            cmd.Parameters.AddWithValue("$len", length);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(new StoredCorners(CornerDetector.Version, [.. corners])));
        }, ct);

    public Task SaveTrackModelAsync(string game, string track, TrackModel model, CancellationToken ct)
        => WriteAsync("""
            INSERT INTO track_models(game, track, length_m, edges, laps_used, updated_at) VALUES ($g, $t, $len, $edges, $laps, $at)
            ON CONFLICT(game, track) DO UPDATE SET length_m = $len, edges = $edges, laps_used = $laps, updated_at = $at
            """, cmd =>
        {
            cmd.Parameters.AddWithValue("$g", game);
            cmd.Parameters.AddWithValue("$t", track);
            cmd.Parameters.AddWithValue("$len", model.Length);
            cmd.Parameters.AddWithValue("$edges", TrackGeometryCodec.Encode(model.Corridor));
            cmd.Parameters.AddWithValue("$laps", model.LapsUsed);
            cmd.Parameters.AddWithValue("$at", model.UpdatedAt.ToUnixTimeMilliseconds());
        }, ct);

    public async Task<TrackModel?> GetTrackModelAsync(string game, string track, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, "SELECT length_m, edges, laps_used, updated_at FROM track_models WHERE game = $g AND track = $t");
        cmd.Parameters.AddWithValue("$g", game);
        cmd.Parameters.AddWithValue("$t", track);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
        var length = r.GetDouble(0);
        if (TrackGeometryCodec.Decode((byte[])r[1], length, TrackGeometrySource.Laps) is not { } corridor) return null;
        return new TrackModel(length, corridor, r.GetInt32(2), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3)));
    }

    public Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct)
        => WriteAsync("""
            INSERT INTO "references"(game, track, car, kind, lap_id) VALUES ($g, $t, $c, $kind, $lap)
            ON CONFLICT(game, track, car) DO UPDATE SET kind = $kind, lap_id = $lap
            """, cmd =>
        {
            AddKey(cmd, game, track, car);
            cmd.Parameters.AddWithValue("$kind", choice.Kind switch
            {
                ReferenceKind.SessionBest => "session_best",
                ReferenceKind.Record => "record",
                _ => "lap",
            });
            cmd.Parameters.AddWithValue("$lap", choice.Kind == ReferenceKind.Lap && choice.LapId is { } id ? id : DBNull.Value);
        }, ct);

    private async Task WriteAsync(string sql, Action<SqliteCommand> bind, CancellationToken ct)
    {
        await EnsureAvailableAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var c = await OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = Cmd(c, null, sql);
            bind(cmd);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _writeError, null);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            Volatile.Write(ref _writeError, ex.Message);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // ---------------------------------------------------------------- rivals (field)

    public async Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct)
    {
        await EnsureAvailableAsync(ct).ConfigureAwait(false);
        if (laps.Count == 0) return;
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var c = await OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct).ConfigureAwait(false);
            var now = _clock.UtcNow;
            var sessions = new Dictionary<SessionKey, long>();

            foreach (var lap in laps)
            {
                if (!sessions.TryGetValue(lap.Session, out var sessionId))
                {
                    sessionId = await ResolveSessionAsync(c, tx, lap.Session, now, ct).ConfigureAwait(false);
                    sessions[lap.Session] = sessionId;

                    // Rival laps keep the session going like the player's do (one race, one session).
                    await using var upd = Cmd(c, tx, "UPDATE sessions SET last_lap_at = $at, last_start_unix = $start WHERE id = $s");
                    upd.Parameters.AddWithValue("$at", now.ToUnixTimeMilliseconds());
                    upd.Parameters.AddWithValue("$start", lap.Session.SessionStartUnix);
                    upd.Parameters.AddWithValue("$s", sessionId);
                    await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                long driverId;
                var d = lap.Driver;
                await using (var up = Cmd(c, tx, """
                    INSERT INTO drivers(session_id, driver_key, name, number, car, car_class) VALUES ($s, $k, $n, $num, $car, $cls)
                    ON CONFLICT(session_id, driver_key) DO UPDATE SET
                        name = excluded.name, number = excluded.number, car = excluded.car, car_class = excluded.car_class
                    RETURNING id
                    """))
                {
                    up.Parameters.AddWithValue("$s", sessionId);
                    up.Parameters.AddWithValue("$k", d.Key);
                    up.Parameters.AddWithValue("$n", d.Name);
                    up.Parameters.AddWithValue("$num", (object?)d.Number ?? DBNull.Value);
                    up.Parameters.AddWithValue("$car", (object?)d.Car ?? DBNull.Value);
                    up.Parameters.AddWithValue("$cls", (object?)d.CarClass ?? DBNull.Value);
                    driverId = (long)(await up.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
                }

                await using var ins = Cmd(c, tx, """
                    INSERT INTO field_laps(driver_id, number, time_ms, s1_ms, s2_ms, s3_ms, valid, flags, recorded_at, path)
                    VALUES ($d, $n, $t, $s1, $s2, $s3, $v, $f, $at, $path)
                    """);
                ins.Parameters.AddWithValue("$d", driverId);
                ins.Parameters.AddWithValue("$n", lap.Number);
                ins.Parameters.AddWithValue("$t", (object?)Ms(lap.LapTimeSeconds) ?? DBNull.Value);
                AddSectors(ins, lap.Sectors);
                ins.Parameters.AddWithValue("$v", lap.Valid is { } valid ? (valid ? 1 : 0) : DBNull.Value);
                ins.Parameters.AddWithValue("$f", (int)lap.Flags);
                ins.Parameters.AddWithValue("$at", now.ToUnixTimeMilliseconds());
                ins.Parameters.AddWithValue("$path", lap.Path.Count > 0 ? FieldPathCodec.Encode(lap.Path) : DBNull.Value);
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _fieldWriteError, null);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            Volatile.Write(ref _fieldWriteError, ex.Message);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct)
    {
        await EnsureAvailableAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var c = await OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct).ConfigureAwait(false);
            int deleted;
            await using (var laps = Cmd(c, tx, "DELETE FROM field_laps WHERE recorded_at < $cut"))
            {
                laps.Parameters.AddWithValue("$cut", (_clock.UtcNow - age).ToUnixTimeMilliseconds());
                deleted = await laps.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await using (var drivers = Cmd(c, tx, "DELETE FROM drivers WHERE NOT EXISTS (SELECT 1 FROM field_laps WHERE driver_id = drivers.id)"))
                await drivers.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            // Sessions created only for rival laps go with them (never one with player laps or a lap a reference points to).
            await using (var sessions = Cmd(c, tx, """
                DELETE FROM sessions WHERE NOT EXISTS (SELECT 1 FROM laps WHERE session_id = sessions.id)
                  AND NOT EXISTS (SELECT 1 FROM drivers WHERE session_id = sessions.id)
                """))
                await sessions.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _fieldWriteError, null);
            return deleted;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            Volatile.Write(ref _fieldWriteError, ex.Message);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, "SELECT id, session_id, driver_key, name, number, car, car_class FROM drivers WHERE session_id = $s ORDER BY id");
        cmd.Parameters.AddWithValue("$s", sessionId);
        var list = new List<StoredDriver>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new StoredDriver(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)));
        return list;
    }

    public async Task<IReadOnlyList<TrackFieldLap>> GetTrackFieldLapsAsync(string game, string track, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, """
            SELECT d.id, d.session_id, d.driver_key, d.name, d.number, d.car, d.car_class,
                   f.id, f.driver_id, f.number, f.time_ms, f.valid, f.flags, f.recorded_at, f.s1_ms, f.s2_ms, f.s3_ms,
                   s.started_at
            FROM (
                SELECT f.*, ROW_NUMBER() OVER (PARTITION BY d.name ORDER BY f.time_ms, f.id) AS rank_of_driver
                FROM field_laps f JOIN drivers d ON d.id = f.driver_id JOIN sessions s ON s.id = d.session_id
                WHERE s.game = $g AND s.track = $t AND f.time_ms IS NOT NULL AND (f.flags & $skip) = 0
            ) f JOIN drivers d ON d.id = f.driver_id JOIN sessions s ON s.id = d.session_id
            WHERE f.rank_of_driver <= $perDriver
            ORDER BY f.time_ms, f.id LIMIT $cap
            """);
        cmd.Parameters.AddWithValue("$g", game);
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$skip", (int)(FieldLapFlags.Partial | FieldLapFlags.InLap | FieldLapFlags.OutLap));
        cmd.Parameters.AddWithValue("$perDriver", TrackFieldLapsPerDriver);
        cmd.Parameters.AddWithValue("$cap", TrackFieldLapCap);
        var list = new List<TrackFieldLap>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var driver = new StoredDriver(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6));
            var lap = new StoredFieldLap(r.GetInt64(7), r.GetInt64(8), r.GetInt32(9), r.GetInt64(10) / 1000.0, ReadSectors(r, 14),
                r.IsDBNull(11) ? null : r.GetInt64(11) != 0, (FieldLapFlags)r.GetInt32(12), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(13)));
            list.Add(new TrackFieldLap(driver, lap, DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(17))));
        }
        return list;
    }

    public async Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, """
            SELECT id, driver_id, number, time_ms, valid, flags, recorded_at, s1_ms, s2_ms, s3_ms
            FROM field_laps WHERE driver_id = $d ORDER BY number, id
            """);
        cmd.Parameters.AddWithValue("$d", driverId);
        var list = new List<StoredFieldLap>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new StoredFieldLap(
                r.GetInt64(0), r.GetInt64(1), r.GetInt32(2),
                r.IsDBNull(3) ? null : r.GetInt64(3) / 1000.0,
                ReadSectors(r, 7),
                r.IsDBNull(4) ? null : r.GetInt64(4) != 0,
                (FieldLapFlags)r.GetInt32(5),
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(6))));
        return list;
    }

    public async Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, "SELECT path FROM field_laps WHERE id = $id");
        cmd.Parameters.AddWithValue("$id", fieldLapId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is byte[] blob ? FieldPathCodec.Decode(blob) : [];
    }

    // ---------------------------------------------------------------- reads

    public async Task<IReadOnlyList<StoredSession>> GetSessionsAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, """
            SELECT s.id, s.game, s.track, s.car, s.session_type, s.driver, s.started_at, s.last_lap_at,
                   (SELECT COUNT(*) FROM laps WHERE session_id = s.id),
                   COALESCE((SELECT MIN(time_ms) FROM laps WHERE session_id = s.id AND pit = 0 AND partial = 0 AND valid = 1),
                            (SELECT MIN(time_ms) FROM laps WHERE session_id = s.id AND pit = 0 AND partial = 0)),
                   s.last_start_unix
            FROM sessions s
            WHERE EXISTS (SELECT 1 FROM laps WHERE session_id = s.id)   -- the player's sessions only (rival laps create sessions too)
            ORDER BY s.last_lap_at DESC, s.id DESC
            """);
        var list = new List<StoredSession>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadSession(r));
        return list;
    }

    public async Task<IReadOnlyList<StoredLap>> GetLapsAsync(long sessionId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, $"SELECT {LapColumns} FROM laps WHERE session_id = $s ORDER BY id");
        cmd.Parameters.AddWithValue("$s", sessionId);
        var list = new List<StoredLap>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadLap(r));
        return list;
    }

    public async Task<IReadOnlyList<LapPoint>> GetPointsAsync(long lapId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, "SELECT points FROM laps WHERE id = $id");
        cmd.Parameters.AddWithValue("$id", lapId);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is byte[] blob ? LapPointsCodec.Decode(blob) : [];
    }

    public async Task<StoredLap?> GetLapAsync(long lapId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        return await GetLapByIdAsync(c, lapId, ct).ConfigureAwait(false);
    }

    public async Task<StoredLap?> GetRecordAsync(string game, string track, string car, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        var id = await RecordIdAsync(c, null, game, track, car, ct).ConfigureAwait(false);
        return id is null ? null : await GetLapByIdAsync(c, id.Value, ct).ConfigureAwait(false);
    }

    public async Task<StoredLap?> GetSessionBestAsync(long sessionId, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, $"SELECT {LapColumns} FROM laps WHERE session_id = $s AND {Eligible} {BestOrder}");
        cmd.Parameters.AddWithValue("$s", sessionId);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? ReadLap(r) : null;
    }

    private static async Task<StoredLap?> GetLapByIdAsync(SqliteConnection c, long id, CancellationToken ct)
    {
        await using var cmd = Cmd(c, null, $"SELECT {LapColumns} FROM laps WHERE id = $id");
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? ReadLap(r) : null;
    }

    private sealed record StoredCorners(int Version, List<Corner> Corners);

    public async Task<(double? Length, IReadOnlyList<Corner>? Corners)> GetTrackAsync(
        string game, string track, string car, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, "SELECT length_m, corners FROM track_cars WHERE game = $g AND track = $t AND car = $c");
        AddKey(cmd, game, track, car);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return (null, null);
        double? length = r.IsDBNull(0) ? null : r.GetDouble(0);
        IReadOnlyList<Corner>? corners = null;
        if (!r.IsDBNull(1))
        {
            // A map from another detector version (or a bare array from before versions) is left for the caller to recompute.
            try { corners = JsonSerializer.Deserialize<StoredCorners>(r.GetString(1)) is { Version: CornerDetector.Version } map ? map.Corners : null; }
            catch (JsonException) { /* unreadable map: caller recomputes it */ }
        }
        return (length, corners);
    }

    public async Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = Cmd(c, null, """SELECT kind, lap_id FROM "references" WHERE game = $g AND track = $t AND car = $c""");
        AddKey(cmd, game, track, car);
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await r.ReadAsync(ct).ConfigureAwait(false)) return new ReferenceChoice(ReferenceKind.SessionBest, null);
        var lapId = r.IsDBNull(1) ? (long?)null : r.GetInt64(1);
        return r.GetString(0) switch
        {
            "record" => new ReferenceChoice(ReferenceKind.Record, null),
            "lap" when lapId is not null => new ReferenceChoice(ReferenceKind.Lap, lapId),
            _ => new ReferenceChoice(ReferenceKind.SessionBest, null),
        };
    }

    // ---------------------------------------------------------------- helpers

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        await EnsureAvailableAsync(ct).ConfigureAwait(false);
        var c = new SqliteConnection(_connectionString);
        try
        {
            await c.OpenAsync(ct).ConfigureAwait(false);
            await using var pragma = c.CreateCommand();
            pragma.CommandText = "PRAGMA busy_timeout=5000";
            await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return c;
        }
        catch
        {
            await c.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction? tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }

    private static void AddKey(SqliteCommand cmd, string game, string track, string car)
    {
        cmd.Parameters.AddWithValue("$g", game);
        cmd.Parameters.AddWithValue("$t", track);
        cmd.Parameters.AddWithValue("$c", car);
    }

    /// <summary>Seconds to whole milliseconds; null for a missing, non-finite, non-positive or over-24-hour time.</summary>
    private static long? Ms(double? seconds)
        => seconds is { } s && double.IsFinite(s) && s > 0 && s <= 86_400 ? (long)Math.Round(s * 1000.0) : null;

    private static void AddSectors(SqliteCommand cmd, SectorTimes sectors)
    {
        cmd.Parameters.AddWithValue("$s1", (object?)Ms(sectors.S1) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$s2", (object?)Ms(sectors.S2) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$s3", (object?)Ms(sectors.S3) ?? DBNull.Value);
    }

    private static SectorTimes ReadSectors(IDataRecord r, int first)
    {
        double? At(int i) => r.IsDBNull(i) ? null : r.GetInt64(i) / 1000.0;
        var s = new SectorTimes(At(first), At(first + 1), At(first + 2));
        return s == SectorTimes.Empty ? SectorTimes.Empty : s;
    }

    private static StoredSession ReadSession(IDataRecord r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(6)),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7)),
        r.GetInt32(8),
        r.IsDBNull(9) ? null : r.GetInt64(9) / 1000.0,
        r.IsDBNull(10) ? null : r.GetInt64(10));

    private static StoredLap ReadLap(IDataRecord r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.GetInt64(3) / 1000.0,
        r.GetInt64(4) != 0, r.GetInt64(5) != 0, r.GetDouble(6),
        DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7)),
        r.GetInt64(8) != 0)
    {
        Sectors = ReadSectors(r, 9),
    };
}
