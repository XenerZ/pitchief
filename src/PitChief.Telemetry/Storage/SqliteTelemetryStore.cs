using System.Data;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;

namespace PitChief.Telemetry.Storage;

/// <summary>
/// SQLite telemetry store. Concurrency model: one short-lived connection per operation (Pooling=False, so the file is
/// never held open between calls); WAL lets the UI read while the service writes; writes are serialised by a semaphore.
/// </summary>
public sealed class SqliteTelemetryStore : ITelemetryStore, IAsyncDisposable
{
    /// <summary>2: sessions.last_start_unix (ruling R12), laps.partial. Version 1 databases are migrated in place.</summary>
    public const int SchemaVersion = 2;
    public const int RetainedLaps = 60;
    private const string UnknownSessionType = "Unknown";

    // Shared "best lap" rule (R4): a valid lap beats any invalid one, then fastest; pit laps are filtered by callers.
    private const string BestOrder = "ORDER BY (valid = 1) DESC, time_ms ASC, id ASC LIMIT 1";
    private const string LapColumns = "id, session_id, number, time_ms, valid, pit, coverage, recorded_at, partial";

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
    private string? _unavailableError;
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private sealed class UnsupportedSchemaException(string message) : Exception(message);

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
        => Volatile.Read(ref _unavailableError) is not null ? TelemetryStoreProblem.Unavailable
            : Volatile.Read(ref _writeError) is not null ? TelemetryStoreProblem.WriteFailed
            : Volatile.Read(ref _recoveryError) is not null ? TelemetryStoreProblem.Recovered
            : TelemetryStoreProblem.None;

    public string? LastError => Volatile.Read(ref _unavailableError) ?? Volatile.Read(ref _writeError) ?? Volatile.Read(ref _recoveryError);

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

        Exec(c, "PRAGMA journal_mode=WAL");
        Exec(c, """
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
                recorded_at INTEGER NOT NULL, points BLOB NOT NULL, partial INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS ix_laps_session ON laps(session_id, id);
            CREATE TABLE IF NOT EXISTS track_cars (
                game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                length_m REAL, corners TEXT, record_lap_id INTEGER,
                PRIMARY KEY (game, track, car));
            CREATE TABLE IF NOT EXISTS "references" (
                game TEXT NOT NULL, track TEXT NOT NULL, car TEXT NOT NULL,
                kind TEXT NOT NULL, lap_id INTEGER,
                PRIMARY KEY (game, track, car));
            """);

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

        if (existingVersion is { } old && old < SchemaVersion) Migrate(c);

        using var check = c.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (!"ok".Equals(check.ExecuteScalar() as string, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Integrity check failed.");
    }

    /// <summary>
    /// Older (unreleased) schema to the current one in one transaction. Column-based, so it is idempotent: a column that
    /// already exists is left alone.
    /// </summary>
    private static void Migrate(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        AddColumnIfMissing(c, tx, "sessions", "last_start_unix", "INTEGER");
        AddColumnIfMissing(c, tx, "laps", "partial", "INTEGER NOT NULL DEFAULT 0");
        using (var ver = c.CreateCommand())
        {
            ver.Transaction = tx;
            ver.CommandText = "UPDATE schema_version SET version = $v";
            ver.Parameters.AddWithValue("$v", SchemaVersion);
            ver.ExecuteNonQuery();
        }

        tx.Commit();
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
                INSERT INTO laps(session_id, number, time_ms, valid, pit, coverage, recorded_at, points, partial)
                VALUES ($s, $n, $t, $v, $p, $cov, $at, $pts, $partial); SELECT last_insert_rowid();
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
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(corners));
        }, ct);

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
            FROM sessions s ORDER BY s.last_lap_at DESC, s.id DESC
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
            try { corners = JsonSerializer.Deserialize<List<Corner>>(r.GetString(1)); }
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
        r.GetInt64(8) != 0);
}
