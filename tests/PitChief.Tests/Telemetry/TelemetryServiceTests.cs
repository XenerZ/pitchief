using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Telemetry;

public sealed class TelemetryServiceTests : IAsyncLifetime
{
    private const double TrackLength = 1000;
    private const double Step = 1.5;
    private static readonly double[] Apexes = [150, 400, 650, 870];
    private static readonly double[] BaseDrops = [70, 60, 50, 80];

    private SessionKey _key = new("Bart", 1000, "AC", "Monza", "GT3", "Practice");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-svc-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly FakeStream _stream = new();
    private readonly CancellationToken _ct = CancellationToken.None;
    private readonly List<IAsyncDisposable> _disposables = [];
    private int _lap = 1;
    private double? _prevLapTime;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        for (var i = _disposables.Count - 1; i >= 0; i--) await _disposables[i].DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ helpers

    private SqliteTelemetryStore NewStore()
    {
        var store = new SqliteTelemetryStore(Path.Combine(_dir, "sessions.db"), _clock);
        _disposables.Add(store);
        return store;
    }

    private TelemetryService NewService(
        ITelemetryStore store, Func<bool>? replaying = null, bool attach = true, ILogger<TelemetryService>? logger = null)
    {
        var service = new TelemetryService(
            _stream, replaying ?? (() => false), store, new LapAnalyzer(), _clock, logger ?? NullLogger<TelemetryService>.Instance);
        _disposables.Add(service);
        if (attach) service.Attach();
        return service;
    }

    /// <summary>Synthetic 1000 m track with 4 corners; speed in km/h.</summary>
    private sealed class Profile
    {
        private readonly double[] _cumulative; // time at every 0.1 m

        public Profile(double boost = 0, double[]? extra = null, double[]? drops = null)
        {
            Boost = boost;
            Drops = [.. (drops ?? BaseDrops).Select((d, k) => d + (extra?[k] ?? 0))];
            const int n = (int)(TrackLength * 10);
            _cumulative = new double[n + 1];
            for (var i = 1; i <= n; i++)
            {
                var v1 = SpeedKmh((i - 1) / 10.0) / 3.6;
                var v2 = SpeedKmh(i / 10.0) / 3.6;
                _cumulative[i] = _cumulative[i - 1] + 0.1 * 0.5 * (1 / v1 + 1 / v2);
            }
        }

        public double Boost { get; }

        public double[] Drops { get; }

        public double LapTime => _cumulative[^1];

        public double SpeedKmh(double d)
        {
            var v = 220 + Boost;
            for (var k = 0; k < Apexes.Length; k++)
            {
                if (Drops[k] <= 0) continue;
                var dist = Math.Abs(d - Apexes[k]);
                dist = Math.Min(dist, TrackLength - dist);
                v -= Drops[k] * Math.Exp(-dist * dist / (2 * 25 * 25));
            }

            return v;
        }

        public double TimeAt(double d)
        {
            var x = d * 10;
            var i = (int)Math.Floor(x);
            if (i >= _cumulative.Length - 1) return _cumulative[^1];
            return _cumulative[i] + (_cumulative[i + 1] - _cumulative[i]) * (x - i);
        }

        public (double Brake, double Throttle) Pedals(double d)
        {
            for (var k = 0; k < Apexes.Length; k++)
            {
                if (Drops[k] <= 0) continue;
                var rel = d - Apexes[k];
                if (rel is >= -50 and <= -5) return (1, 0);
                if (rel is > -5 and <= 15) return (0, 0);
            }

            return (0, 1);
        }
    }

    private static readonly Profile Base = new();

    private PlayerTelemetry Frame(int lap, double d, double t, Profile p, bool valid) => new()
    {
        CurrentLap = lap,
        LapDistance = d,
        CurrentLapTime = t,
        SpeedMs = p.SpeedKmh(d) / 3.6,
        Brake = p.Pedals(d).Brake,
        Throttle = p.Pedals(d).Throttle,
        Gear = 3,
        X = d,
        Z = 0,
        LastLapTime = _prevLapTime,
        LapValid = valid,
        InPitLane = false,
    };

    private void Push(PlayerTelemetry frame, int stepMs = 48)
    {
        _clock.Advance(TimeSpan.FromMilliseconds(stepMs));
        _stream.Push(new RaceState(_key, FuelEstimate.None, _clock.UtcNow, null, true) { Player = frame });
    }

    /// <summary>Drives one full lap (its first frame completes the previous lap).</summary>
    private void DriveLap(Profile p, bool valid = true)
    {
        for (var k = 0; k * Step < TrackLength; k++)
        {
            var d = k * Step;
            Push(Frame(_lap, d, p.TimeAt(d), p, valid));
        }

        _prevLapTime = p.LapTime;
        _lap++;
    }

    /// <summary>A frame of the lap in progress at distance <paramref name="d"/> and lap time <paramref name="t"/>.</summary>
    private void At(double d, double t, int stepMs = 48, Profile? p = null) => Push(Frame(_lap, d, t, p ?? Base, true), stepMs);

    private void CrossLine(Profile? next = null) => At(0, 0, p: next);

    // ------------------------------------------------------------------ tests

    [Fact]
    public async Task Delta_is_current_time_minus_reference_time_at_distance()
    {
        var store = NewStore();
        var svc = NewService(store);

        DriveLap(Base);  // out lap: partial, never a reference
        DriveLap(Base);
        CrossLine();
        At(500, Base.TimeAt(500) + 0.7);
        await svc.DrainAsync();

        Assert.Equal(ReferenceKind.SessionBest, svc.Delta.Reference.Kind);
        Assert.NotNull(svc.Delta.DeltaSeconds);
        Assert.Equal(0.7, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(Base.LapTime + 0.7, svc.Delta.PredictedLapSeconds!.Value, 0.02);

        // A specific stored lap as the reference: persisted and applied at once.
        var lapId = svc.LastSummary!.Lap!.Id;
        var set = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Lap, lapId), _ct);
        await svc.DrainAsync();
        await set;
        Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, lapId), svc.Reference);
        Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, lapId), await store.GetReferenceAsync("AC", "Monza", "GT3", _ct));

        At(600, Base.TimeAt(600) - 0.4);
        await svc.DrainAsync();
        Assert.Equal(-0.4, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(Base.LapTime - 0.4, svc.Delta.PredictedLapSeconds!.Value, 0.02);
        Assert.Equal(ReferenceKind.Lap, svc.Delta.Reference.Kind);
    }

    [Fact]
    public async Task Without_reference_delta_is_null()
    {
        var svc = NewService(NewStore());

        At(0, 0);
        At(500, 9);
        await svc.DrainAsync();
        Assert.Null(svc.Delta.DeltaSeconds);
        Assert.Null(svc.Delta.PredictedLapSeconds);

        // Finishing the out lap gives a summary, but a partial lap never becomes the reference.
        _lap = 1;
        DriveLap(Base);
        CrossLine();
        At(500, 9);
        await svc.DrainAsync();
        Assert.NotNull(svc.LastSummary);
        Assert.Null(svc.LastSummary!.DiffToReferenceSeconds);
        Assert.Empty(svc.LastSummary.TopLosses);
        Assert.Null(svc.Delta.DeltaSeconds);
        Assert.Null(svc.Delta.PredictedLapSeconds);
    }

    [Fact]
    public async Task Reference_lap_is_published_including_the_in_memory_session_best_in_replay()
    {
        var svc = NewService(NewStore(), replaying: () => true);
        var raised = 0;
        svc.Changed += () => Interlocked.Increment(ref raised);
        Assert.Null(svc.ReferenceLap);

        DriveLap(Base);
        DriveLap(Base);
        CrossLine();
        await svc.DrainAsync();

        var reference = svc.ReferenceLap;
        Assert.NotNull(reference);
        Assert.Null(reference!.LapId); // replay: never stored
        Assert.True(reference.Valid);
        Assert.Equal(Base.LapTime, reference.LapTimeSeconds, 0.01);
        Assert.Equal(500, reference.Points.Count);
        Assert.True(raised > 0);

        // A faster lap becomes the new session best and is published as the new reference.
        var fast = new Profile(boost: 10);
        DriveLap(fast);
        CrossLine();
        await svc.DrainAsync();
        Assert.Equal(fast.LapTime, svc.ReferenceLap!.LapTimeSeconds, 0.01);
        Assert.NotSame(reference, svc.ReferenceLap);
    }

    [Fact]
    public async Task Reference_lap_marks_an_invalid_lap_used_without_a_valid_one()
    {
        var svc = NewService(NewStore());

        DriveLap(Base);
        DriveLap(Base, valid: false);
        CrossLine();
        await svc.DrainAsync();

        Assert.NotNull(svc.ReferenceLap);
        Assert.False(svc.ReferenceLap!.Valid);
        Assert.NotNull(svc.ReferenceLap.LapId);
    }

    [Fact]
    public async Task Completed_lap_produces_summary_with_top_3_losses()
    {
        var svc = NewService(NewStore());
        var slow = new Profile(extra: [0, 15, 25, 35]);

        DriveLap(Base);
        DriveLap(Base);
        DriveLap(slow);
        CrossLine();
        await svc.DrainAsync();

        var s = svc.LastSummary;
        Assert.NotNull(s);
        Assert.Equal(3, s!.Number);
        Assert.NotNull(s.Lap);
        Assert.Equal(3, s.Lap!.Number);
        Assert.Equal(slow.LapTime, s.LapTimeSeconds, 0.01);
        Assert.Equal(slow.LapTime - Base.LapTime, s.DiffToReferenceSeconds!.Value, 0.01);
        Assert.Equal(4, s.Corners.Count);
        Assert.Equal(new[] { 4, 3, 2 }, s.TopLosses.Select(c => c.Corner.Number));
        Assert.All(s.TopLosses, c => Assert.True(c.TimeLossSeconds > 0));
        Assert.NotEmpty(s.TopLosses[0].Comments);
    }

    [Fact]
    public async Task Session_best_reference_updates_after_a_faster_lap()
    {
        var svc = NewService(NewStore());
        var fast = new Profile(boost: 10);
        var fasterButInvalid = new Profile(boost: 20);

        DriveLap(Base);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine();
        At(500, fast.TimeAt(500));
        await svc.DrainAsync();
        Assert.Equal(0, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(fast.LapTime, svc.Delta.PredictedLapSeconds!.Value, 0.02);
        Assert.Equal(fast.LapTime - Base.LapTime, svc.LastSummary!.DiffToReferenceSeconds!.Value, 0.01);

        // R4: a valid lap is preferred over a faster invalid one. The partial lap in progress is abandoned.
        _lap++;
        DriveLap(fasterButInvalid, valid: false);
        CrossLine();
        At(500, fast.TimeAt(500));
        await svc.DrainAsync();
        Assert.Equal(0, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(fast.LapTime, svc.Delta.PredictedLapSeconds!.Value, 0.02);
    }

    [Fact]
    public async Task Record_change_recomputes_corners_but_summary_keeps_its_own_list()
    {
        var store = NewStore();
        var svc = NewService(store);
        var threeCorners = new Profile(drops: [70, 60, 0, 80]);
        var newRecord = new Profile(boost: 25);  // faster, with the extra corner at 650 m

        DriveLap(Base);
        DriveLap(threeCorners);
        CrossLine(newRecord);  // the next lap starts at the new record's speed
        await svc.DrainAsync();
        var first = svc.LastSummary!;
        Assert.Equal(2, first.Number);
        Assert.Equal(3, first.Corners.Count);

        DriveLap(newRecord);  // continues the lap the CrossLine frame started
        CrossLine();
        await svc.DrainAsync();
        var second = svc.LastSummary!;
        Assert.Equal(3, second.Number);
        Assert.Equal(4, second.Corners.Count);

        // The earlier analysis keeps its numbering: Z3 is still the corner at 870 m.
        Assert.Equal(3, first.Corners.Count);
        Assert.InRange(first.Corners[2].ApexIndex, 430, 440);
        Assert.InRange(second.Corners[2].ApexIndex, 320, 330);
        Assert.InRange(second.Corners[3].ApexIndex, 430, 440);

        var (_, cached) = await store.GetTrackAsync("AC", "Monza", "GT3", _ct);
        Assert.Equal(4, cached!.Count);

        // A slower lap does not change the record, so the map is not recomputed.
        DriveLap(Base);
        CrossLine();
        await svc.DrainAsync();
        Assert.Equal(4, svc.LastSummary!.Number);
        Assert.Same(second.Corners, svc.LastSummary.Corners);
    }

    [Fact]
    public async Task Replay_analyses_live_but_does_not_write()
    {
        var store = NewStore();
        var other = new SessionKey("Bart", 1, "AC", "Spa", "GT3", "Practice");
        var pts = Enumerable.Range(0, 500).Select(i => new LapPoint(i * 2, i * 0.2f, 150, 1, 0, 3, 0, i, 0)).ToList();
        await store.SaveLapAsync(new RecordedLap(other, 2, 100, true, false, 1, 1000, pts), _ct);

        var svc = NewService(store, replaying: () => true);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(Base);
        DriveLap(slow);
        CrossLine();
        At(500, Base.TimeAt(500) + 0.5);
        await svc.DrainAsync();

        var s = svc.LastSummary;
        Assert.NotNull(s);
        Assert.Null(s!.Lap);
        Assert.Equal(3, s.Number);
        Assert.Equal(slow.LapTime - Base.LapTime, s.DiffToReferenceSeconds!.Value, 0.01);
        Assert.Equal(3, s.TopLosses.Count);
        Assert.Equal(0.5, svc.Delta.DeltaSeconds!.Value, 0.02);

        Assert.Single(await store.GetSessionsAsync(_ct));
        var track = await store.GetTrackAsync("AC", "Monza", "GT3", _ct);
        Assert.Null(track.Length);
        Assert.Null(track.Corners);

        var set = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Record, null), _ct);
        await svc.DrainAsync();
        await set;
        Assert.Equal(ReferenceKind.SessionBest, (await store.GetReferenceAsync("AC", "Monza", "GT3", _ct)).Kind);
    }

    [Fact]
    public async Task Store_failure_keeps_live_analysis_running()
    {
        Func<Exception>[] failures =
        [
            () => new InvalidOperationException("Telemetry store is unavailable."),
            () => new SqliteException("database is locked", 5),
            () => new IOException("disk full"),
            () => new ArgumentException("bad lap"),
        ];
        var slow = new Profile(extra: [0, 15, 25, 35]);

        foreach (var failure in failures)
        {
            _lap = 1;
            _prevLapTime = null;
            var svc = NewService(new FailingStore(failure));
            DriveLap(Base);
            DriveLap(Base);
            DriveLap(slow);
            CrossLine();
            At(500, Base.TimeAt(500) + 0.3);
            await svc.DrainAsync();

            var s = svc.LastSummary;
            Assert.NotNull(s);
            Assert.Null(s!.Lap);
            Assert.Equal(3, s.Number);
            Assert.Equal(3, s.TopLosses.Count);
            Assert.Equal(slow.LapTime - Base.LapTime, s.DiffToReferenceSeconds!.Value, 0.01);
            Assert.Equal(0.3, svc.Delta.DeltaSeconds!.Value, 0.02);

            var set = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Record, null), _ct);
            await svc.DrainAsync();
            await set;
            Assert.Equal(ReferenceKind.Record, svc.Reference.Kind);

            // Without a readable record the in-memory session best stands in.
            At(600, Base.TimeAt(600) + 0.3);
            await svc.DrainAsync();
            Assert.Equal(0.3, svc.Delta.DeltaSeconds!.Value, 0.02);

            await svc.DisposeAsync();
            _stream.Clear();
        }
    }

    [Fact]
    public async Task Processing_runs_off_the_stream_thread()
    {
        using var gate = new ManualResetEventSlim(false);
        var store = new GatedStore(NewStore(), gate);
        var svc = NewService(store, attach: false);
        var summary = new TaskCompletionSource<LapSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        svc.Changed += () =>
        {
            if (svc.LastSummary is { Number: 2 } s) summary.TrySetResult(s);
        };
        await svc.StartAsync(_ct);

        var sw = Stopwatch.StartNew();
        DriveLap(Base);
        DriveLap(Base);   // the out lap completes on the first frame: the consumer now blocks in SaveLapAsync
        CrossLine();
        sw.Stop();

        Assert.True(store.SaveEntered.Wait(TimeSpan.FromSeconds(10)), "SaveLapAsync was never called");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"stream callbacks took {sw.Elapsed}");
        Assert.NotEqual(Environment.CurrentManagedThreadId, store.SaveThreadId);
        Assert.False(summary.Task.IsCompleted);

        gate.Set();
        var s = await summary.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(s.Lap);
        Assert.Null(s.DiffToReferenceSeconds); // only the out lap preceded it
    }

    [Fact]
    public async Task Delta_changes_are_throttled_to_10_hz()
    {
        var svc = NewService(NewStore());
        DriveLap(Base);
        DriveLap(Base);
        CrossLine();
        await svc.DrainAsync();

        var raised = 0;
        svc.Changed += () => raised++;
        for (var i = 1; i <= 20; i++)
        {
            // 400 ms at 50 Hz; processed frame by frame so the service sees the clock of each frame.
            At(i * 10, Base.TimeAt(i * 10) + i * 0.01, stepMs: 20);
            await svc.DrainAsync();
        }

        Assert.InRange(raised, 3, 5);
        Assert.Equal(0.2, svc.Delta.DeltaSeconds!.Value, 0.02);
    }

    [Fact]
    public async Task Session_best_is_seeded_from_the_stored_session_after_a_restart()
    {
        var store = NewStore();
        var fast = new Profile(boost: 10);
        var first = NewService(store);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine();
        await first.DrainAsync();
        await first.DisposeAsync();

        // PitChief restarted one minute later; the store continues the same session.
        _clock.Advance(TimeSpan.FromMinutes(1));
        var second = NewService(store);
        At(500, fast.TimeAt(500) + 0.25);
        await second.DrainAsync();

        Assert.Equal(0.25, second.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(fast.LapTime + 0.25, second.Delta.PredictedLapSeconds!.Value, 0.02);
    }

    [Fact]
    public async Task New_stored_session_resets_the_session_best()
    {
        var store = NewStore();
        var svc = NewService(store);
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine();
        await svc.DrainAsync();
        var oldSession = svc.LastSummary!.Lap!.SessionId;

        // A new practice on the same track/car/type hours later: the store starts a new session.
        _clock.Advance(TimeSpan.FromHours(2));
        _key = _key with { SessionStartUnix = 5000 };
        _lap = 1;
        _prevLapTime = null;
        DriveLap(Base);
        DriveLap(slow);
        CrossLine();
        At(500, slow.TimeAt(500));
        await svc.DrainAsync();

        Assert.NotEqual(oldSession, svc.LastSummary!.Lap!.SessionId);
        Assert.Null(svc.LastSummary.DiffToReferenceSeconds); // the old session's best is not this session's reference
        Assert.Equal(0, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(slow.LapTime, svc.Delta.PredictedLapSeconds!.Value, 0.02);
    }

    [Fact]
    public async Task Same_key_after_a_long_pause_continues_the_stored_session_and_keeps_the_session_best()
    {
        var store = NewStore();
        var svc = NewService(store);
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine(slow);
        await svc.DrainAsync();
        var session = svc.LastSummary!.Lap!.SessionId;

        _clock.Advance(TimeSpan.FromMinutes(8));
        DriveLap(slow);
        CrossLine();
        await svc.DrainAsync();

        Assert.Equal(session, svc.LastSummary!.Lap!.SessionId);
        Assert.Equal(slow.LapTime - fast.LapTime, svc.LastSummary.DiffToReferenceSeconds!.Value, 0.01);
    }

    [Fact]
    public async Task Without_store_the_same_key_after_a_long_pause_keeps_the_session_best()
    {
        var svc = NewService(new FailingStore(() => new IOException("disk gone")));
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine(slow);
        await svc.DrainAsync();

        _clock.Advance(TimeSpan.FromMinutes(8));
        DriveLap(slow);
        CrossLine();
        await svc.DrainAsync();

        Assert.Equal(slow.LapTime - fast.LapTime, svc.LastSummary!.DiffToReferenceSeconds!.Value, 0.01);
    }

    [Fact]
    public async Task Without_store_a_new_key_within_5_minutes_keeps_the_session_best()
    {
        var svc = NewService(new FailingStore(() => new IOException("disk gone")));
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine(slow);
        await svc.DrainAsync();

        _clock.Advance(TimeSpan.FromMinutes(3));
        _key = _key with { SessionStartUnix = 2000, Driver = "Restarted" }; // watchdog restart of CrewChief
        DriveLap(slow); // partial first lap under the new key
        DriveLap(slow);
        CrossLine();
        await svc.DrainAsync();

        Assert.Equal(slow.LapTime - fast.LapTime, svc.LastSummary!.DiffToReferenceSeconds!.Value, 0.01);
    }

    [Fact]
    public async Task Without_store_a_new_key_after_5_minutes_resets_the_session_best()
    {
        var svc = NewService(new FailingStore(() => new IOException("disk gone")));
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        DriveLap(Base);
        DriveLap(fast);
        CrossLine(slow);
        await svc.DrainAsync();

        _clock.Advance(TimeSpan.FromMinutes(6));
        _key = _key with { SessionStartUnix = 2000 }; // CrewChief started again: another key
        DriveLap(slow); // partial first lap under the new key
        DriveLap(slow);
        CrossLine();
        At(500, slow.TimeAt(500));
        await svc.DrainAsync();

        Assert.Null(svc.LastSummary!.DiffToReferenceSeconds);
        Assert.Equal(0, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.Equal(slow.LapTime, svc.Delta.PredictedLapSeconds!.Value, 0.02);
    }

    [Fact]
    public async Task Reference_chosen_before_telemetry_is_kept_and_persisted()
    {
        var store = NewStore();
        var svc = NewService(store);
        var set = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Record, null), _ct);
        await svc.DrainAsync();
        await set;

        At(0, 0);
        At(100, 1.7);
        await svc.DrainAsync();

        Assert.Equal(ReferenceKind.Record, svc.Reference.Kind);
        Assert.Equal(ReferenceKind.Record, svc.Delta.Reference.Kind);
        Assert.Equal(ReferenceKind.Record, (await store.GetReferenceAsync("AC", "Monza", "GT3", _ct)).Kind);
    }

    [Fact]
    public async Task Delta_has_no_spike_when_distance_wraps_before_the_lap_time()
    {
        var svc = NewService(NewStore());
        DriveLap(Base);
        DriveLap(Base);
        CrossLine();
        await svc.DrainAsync();

        // Distance already past the line, lap time not yet reset: the car is at the end of the reference lap.
        At(3, Base.LapTime + 0.1);
        await svc.DrainAsync();

        Assert.Equal(0.1, svc.Delta.DeltaSeconds!.Value, 0.05);
    }

    [Fact]
    public async Task Failed_reference_read_on_track_switch_resets_to_session_best()
    {
        using var open = new ManualResetEventSlim(true);
        var store = new GatedStore(NewStore(), open) { FailReferenceForTrack = "Spa" };
        var svc = NewService(store);
        DriveLap(Base);
        DriveLap(Base);
        CrossLine();
        await svc.DrainAsync();
        var set = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Lap, svc.LastSummary!.Lap!.Id), _ct);
        await svc.DrainAsync();
        await set;
        Assert.Equal(ReferenceKind.Lap, svc.Reference.Kind);

        _key = _key with { Track = "Spa" };
        _lap = 1;
        At(0, 0);
        await svc.DrainAsync();

        Assert.Equal(new ReferenceChoice(ReferenceKind.SessionBest, null), svc.Reference);
    }

    [Fact]
    public async Task Corrupt_points_of_the_reference_lap_leave_it_unresolved_and_the_service_running()
    {
        var store = NewStore();
        var fast = new Profile(boost: 10);
        var slow = new Profile(extra: [0, 15, 25, 35]);
        var first = NewService(store);
        DriveLap(Base);
        DriveLap(fast);
        DriveLap(slow);
        CrossLine();
        await first.DrainAsync();
        var slowId = first.LastSummary!.Lap!.Id;
        var set = first.SetReferenceAsync(new ReferenceChoice(ReferenceKind.Lap, slowId), _ct);
        await first.DrainAsync();
        await set;
        await first.DisposeAsync();
        _stream.Clear();

        using (var c = new SqliteConnection($"Data Source={Path.Combine(_dir, "sessions.db")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE laps SET points = x'0102' WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", slowId);
            cmd.ExecuteNonQuery();
        }

        // Track load resolves the stored lap choice: its blob is unreadable (InvalidDataException).
        var logger = new ListLogger<TelemetryService>();
        var svc = NewService(store, logger: logger);
        At(100, 1.7);
        await svc.DrainAsync();

        Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, slowId), svc.Reference);
        Assert.Null(svc.ReferenceLap);
        Assert.Null(svc.Delta.DeltaSeconds);
        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Error);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning);

        // Still working: another reference applies at once (the seeded session best).
        var back = svc.SetReferenceAsync(new ReferenceChoice(ReferenceKind.SessionBest, null), _ct);
        await svc.DrainAsync();
        await back;
        At(500, fast.TimeAt(500) + 0.2);
        await svc.DrainAsync();
        Assert.Equal(0.2, svc.Delta.DeltaSeconds!.Value, 0.02);
        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Error);
    }

    // ------------------------------------------------------------------ fakes

    private sealed class ListLogger<T> : ILogger<T>
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message)> Entries
        {
            get { lock (_entries) return [.. _entries]; }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries) _entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private sealed class FakeStream : IRaceStateStream
    {
        private readonly List<Action<RaceState>> _subscribers = [];

        public RaceState Current { get; private set; } = RaceState.Empty;

        public IDisposable Subscribe(Action<RaceState> onState, double maxHz)
        {
            _subscribers.Add(onState);
            return new Unsubscriber(() => _subscribers.Remove(onState));
        }

        public void Push(RaceState state)
        {
            Current = state;
            foreach (var s in _subscribers.ToList()) s(state);
        }

        public void Clear() => _subscribers.Clear();

        private sealed class Unsubscriber(Action dispose) : IDisposable
        {
            public void Dispose() => dispose();
        }
    }

    private sealed class FailingStore(Func<Exception> failure) : ITelemetryStore
    {
        public string? LastError => "failing";
        public TelemetryStoreProblem Problem => TelemetryStoreProblem.Unavailable;
        public Task<long> SaveLapAsync(RecordedLap lap, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<StoredSession>> GetSessionsAsync(CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<StoredLap>> GetLapsAsync(long sessionId, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<LapPoint>> GetPointsAsync(long lapId, CancellationToken ct) => throw failure();
        public Task<StoredLap?> GetLapAsync(long lapId, CancellationToken ct) => throw failure();
        public Task<StoredLap?> GetRecordAsync(string game, string track, string car, CancellationToken ct) => throw failure();
        public Task<StoredLap?> GetSessionBestAsync(long sessionId, CancellationToken ct) => throw failure();
        public Task<(double? Length, IReadOnlyList<Corner>? Corners)> GetTrackAsync(string game, string track, string car, CancellationToken ct) => throw failure();
        public Task SaveTrackAsync(string game, string track, string car, double length, IReadOnlyList<Corner> corners, CancellationToken ct) => throw failure();
        public Task<PitChief.Telemetry.Track.TrackModel?> GetTrackModelAsync(string game, string track, CancellationToken ct) => throw failure();
        public Task SaveTrackModelAsync(string game, string track, PitChief.Telemetry.Track.TrackModel model, CancellationToken ct) => throw failure();
        public Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct) => throw failure();
        public Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct) => throw failure();
        public Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<TrackFieldLap>> GetTrackFieldLapsAsync(string game, string track, CancellationToken ct) => throw failure();
        public Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct) => throw failure();
        public Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct) => throw failure();
    }

    /// <summary>Blocks the calling thread in <see cref="SaveLapAsync"/> until the gate opens.</summary>
    private sealed class GatedStore(ITelemetryStore inner, ManualResetEventSlim gate) : ITelemetryStore
    {
        public ManualResetEventSlim SaveEntered { get; } = new(false);
        public int SaveThreadId { get; private set; }
        public string? LastError => inner.LastError;
        public TelemetryStoreProblem Problem => inner.Problem;

        public Task<long> SaveLapAsync(RecordedLap lap, CancellationToken ct)
        {
            SaveThreadId = Environment.CurrentManagedThreadId;
            SaveEntered.Set();
            gate.Wait(TimeSpan.FromSeconds(30), ct);
            return inner.SaveLapAsync(lap, ct);
        }

        public Task<IReadOnlyList<StoredSession>> GetSessionsAsync(CancellationToken ct) => inner.GetSessionsAsync(ct);
        public Task<IReadOnlyList<StoredLap>> GetLapsAsync(long sessionId, CancellationToken ct) => inner.GetLapsAsync(sessionId, ct);
        public Task<IReadOnlyList<LapPoint>> GetPointsAsync(long lapId, CancellationToken ct) => inner.GetPointsAsync(lapId, ct);
        public Task<StoredLap?> GetLapAsync(long lapId, CancellationToken ct) => inner.GetLapAsync(lapId, ct);
        public Task<StoredLap?> GetRecordAsync(string game, string track, string car, CancellationToken ct) => inner.GetRecordAsync(game, track, car, ct);
        public Task<StoredLap?> GetSessionBestAsync(long sessionId, CancellationToken ct) => inner.GetSessionBestAsync(sessionId, ct);
        public Task<(double? Length, IReadOnlyList<Corner>? Corners)> GetTrackAsync(string game, string track, string car, CancellationToken ct) => inner.GetTrackAsync(game, track, car, ct);
        public Task SaveTrackAsync(string game, string track, string car, double length, IReadOnlyList<Corner> corners, CancellationToken ct) => inner.SaveTrackAsync(game, track, car, length, corners, ct);
        public Task<PitChief.Telemetry.Track.TrackModel?> GetTrackModelAsync(string game, string track, CancellationToken ct) => inner.GetTrackModelAsync(game, track, ct);
        public Task SaveTrackModelAsync(string game, string track, PitChief.Telemetry.Track.TrackModel model, CancellationToken ct) => inner.SaveTrackModelAsync(game, track, model, ct);
        public string? FailReferenceForTrack { get; set; }
        public Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct)
            => track == FailReferenceForTrack ? throw new IOException("reference unreadable") : inner.GetReferenceAsync(game, track, car, ct);
        public Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct) => inner.SetReferenceAsync(game, track, car, choice, ct);
        public Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct) => inner.SaveFieldLapsAsync(laps, ct);
        public Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct) => inner.GetDriversAsync(sessionId, ct);
        public Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct) => inner.GetFieldLapsAsync(driverId, ct);
        public Task<IReadOnlyList<TrackFieldLap>> GetTrackFieldLapsAsync(string game, string track, CancellationToken ct) => inner.GetTrackFieldLapsAsync(game, track, ct);
        public Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct) => inner.GetFieldPathAsync(fieldLapId, ct);
        public Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct) => inner.DeleteFieldDataOlderThanAsync(age, ct);
    }
}
