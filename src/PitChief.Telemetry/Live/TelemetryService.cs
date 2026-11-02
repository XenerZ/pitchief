using System.Data.Common;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;

namespace PitChief.Telemetry.Live;

/// <summary>
/// Live analysis of every telemetry frame: lap recording, delta to the chosen reference, a <see cref="LapSummary"/> per
/// finished lap and saving laps to the store.
/// </summary>
/// <remarks>
/// Threading: the stream callback only enqueues (it runs on the bridge consumer thread); one consumer task owns all
/// mutable state and does the recorder, analysis and store calls. Public properties are safe to read from any thread.
/// Store failures are logged and never stop the live analysis: session laps are kept in memory, so the session-best
/// reference keeps working without a database. During a replay (<c>isReplaying</c> true when the frame arrived) laps are
/// analysed but nothing is written.
/// </remarks>
public sealed class TelemetryService(
    IRaceStateStream stream,
    Func<bool> isReplaying,
    ITelemetryStore store,
    ILapAnalyzer analyzer,
    IClock clock,
    ILogger<TelemetryService> logger) : ITelemetryService, IAsyncDisposable
{
    /// <summary>Minimum share of covered distance bins for a lap to be analysed.</summary>
    public const double AnalysisCoverage = 0.85;

    public const int MaxTopLosses = 3;

    private static readonly TimeSpan DeltaInterval = TimeSpan.FromMilliseconds(100);
    private static readonly ReferenceChoice DefaultChoice = new(ReferenceKind.SessionBest, null);

    private readonly Channel<Item> _queue = Channel.CreateUnbounded<Item>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();

    // Stream callback thread / lifecycle.
    private PlayerTelemetry? _lastFrame;
    private IDisposable? _subscription;
    private Task? _consumer;
    private int _disposed;

    // Read from any thread.
    private LiveDelta _delta = new(null, null, DefaultChoice);
    private volatile LapSummary? _lastSummary;
    private volatile ReferenceChoice _choice = DefaultChoice;
    private volatile ReferenceLapInfo? _referenceLap;

    // Consumer only.
    private readonly Dictionary<long, IReadOnlyList<LapPoint>> _points = [];
    private LapRecorder? _recorder;
    private DateTimeOffset _discardLoggedAt = DateTimeOffset.MinValue;
    private int _discardsSuppressed;
    private (string Game, string Track, string Car)? _track;
    private string? _sessionType;
    private bool _replaying;
    private double? _trackLength;
    private double? _sourceTrackLength;   // as the game reports it (SimHub), preferred over the length learned from laps
    private RefLap? _sessionBest;
    private RefLap? _record;
    private RefLap? _reference;
    private IReadOnlyList<Corner> _corners = [];
    private RefLap? _cornerSource;
    private DateTimeOffset? _lastDeltaRaise;
    private long? _sessionId;          // stored session the current laps belong to, when known
    private DateTimeOffset? _lastLapAt;
    private SessionKey? _lastLapKey;   // key the previous lap was driven under (with _lastLapAt: the in-memory continuity)
    private ReferenceChoice? _pendingChoice; // chosen before the first frame named a game/track/car

    public LiveDelta Delta
    {
        get { lock (_gate) return _delta; }
    }

    public LapSummary? LastSummary => _lastSummary;

    public ReferenceChoice Reference => _choice;

    public ReferenceLapInfo? ReferenceLap => _referenceLap;

    public event Action? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (_consumer is not null) return Task.CompletedTask;
        _consumer = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
        Attach();
        return Task.CompletedTask;
    }

    public Task SetReferenceAsync(ReferenceChoice choice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (choice.Kind == ReferenceKind.Lap && choice.LapId is null)
            throw new ArgumentException("A lap reference needs a lap id.", nameof(choice));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.Writer.TryWrite(new ReferenceItem(choice, done))) throw new ObjectDisposedException(nameof(TelemetryService));
        return done.Task.WaitAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _subscription?.Dispose();
        _queue.Writer.TryComplete();
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_consumer is not null)
        {
            try { await _consumer.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        while (_queue.Reader.TryRead(out var item))
            if (item is ReferenceItem r) r.Done.TrySetCanceled();
        _cts.Dispose();
    }

    // ---------------------------------------------------------------- test hooks

    /// <summary>Subscribes to the stream without starting the consumer task (tests drive it with <see cref="DrainAsync"/>).</summary>
    internal void Attach() => _subscription ??= stream.Subscribe(OnState, 0);

    /// <summary>Processes every queued item on the caller's thread. Never use together with <see cref="StartAsync"/>.</summary>
    internal async Task DrainAsync()
    {
        while (_queue.Reader.TryRead(out var item)) await ProcessAsync(item, _cts.Token).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- stream thread

    private void OnState(RaceState state)
    {
        if (state.Session is not { } key || state.Player is not { } frame) return;

        // Snapshot-only or InSession-only updates repeat the same sample instance: the recorder must see each one once.
        if (ReferenceEquals(frame, _lastFrame)) return;
        _lastFrame = frame;
        _queue.Writer.TryWrite(new FrameItem(key, frame, state.Info?.TrackLength, isReplaying()));
    }

    // ---------------------------------------------------------------- consumer

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var item in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                await ProcessAsync(item, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task ProcessAsync(Item item, CancellationToken ct)
    {
        try
        {
            switch (item)
            {
                case FrameItem f:
                    await OnFrameAsync(f, ct).ConfigureAwait(false);
                    break;
                case ReferenceItem r:
                    try
                    {
                        await ApplyReferenceAsync(r.Choice, ct).ConfigureAwait(false);
                        r.Done.TrySetResult();
                    }
                    catch (Exception ex)
                    {
                        r.Done.TrySetException(ex);
                        throw;
                    }
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Last resort: one bad frame or lap must never stop the queue.
            logger.LogError(ex, "Telemetry analysis failed for one item; continuing");
        }
    }

    private async Task OnFrameAsync(FrameItem item, CancellationToken ct)
    {
        var key = item.Session;
        var track = (key.Game, key.Track, key.Car);

        // Entering or leaving a replay starts from a clean slate: replayed laps never mix with live ones.
        if (_recorder is null || item.Replaying != _replaying || _track != track)
        {
            _replaying = item.Replaying;
            await LoadTrackAsync(track, key, ct).ConfigureAwait(false);
        }

        if (!key.IsNewSessionMarker)
        {
            if (_sessionType is not null && _sessionType != key.SessionType)
            {
                // Practice -> qualifying etc.: a new session, so a new session best.
                _sessionBest = null;
                _sessionId = null;
                if (UseReference(await ResolveReferenceAsync(ct).ConfigureAwait(false))) Raise();
            }

            _sessionType = key.SessionType;
        }

        _sourceTrackLength = item.TrackLength;
        var lap = _recorder!.OnSample(key, item.Frame);
        if (lap is not null) await OnLapAsync(lap, item.Replaying, ct).ConfigureAwait(false);

        UpdateDelta(item.Frame);
    }

    private async Task LoadTrackAsync((string Game, string Track, string Car) track, SessionKey key, CancellationToken ct)
    {
        _track = track;
        _recorder = new LapRecorder(() => _sourceTrackLength ?? _trackLength, OnLapDiscarded);
        logger.LogInformation("Telemetry analysis for {Game} / {Track} / {Car}", track.Game, track.Track, track.Car);
        _sessionType = null;
        _trackLength = null;
        _sessionBest = null;
        _sessionId = null;
        _lastLapAt = null;
        _lastLapKey = null;
        _record = null;
        UseReference(null);
        _corners = [];
        _cornerSource = null;
        _points.Clear();

        IReadOnlyList<Corner>? cached = null;
        try
        {
            (_trackLength, cached) = await store.GetTrackAsync(track.Game, track.Track, track.Car, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not read the track map of {Track}/{Car}", track.Track, track.Car);
        }

        try
        {
            _choice = await store.GetReferenceAsync(track.Game, track.Track, track.Car, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            // Never keep the previous track's choice: its lap id belongs to another track.
            logger.LogWarning(ex, "Could not read the reference choice of {Track}/{Car}; using the session best", track.Track, track.Car);
            _choice = DefaultChoice;
        }

        if (_pendingChoice is { } pending)
        {
            // Chosen in the UI before any telemetry arrived: it wins over the stored choice and is persisted now.
            _pendingChoice = null;
            _choice = pending;
            await PersistChoiceAsync(pending, ct).ConfigureAwait(false);
        }

        await RefreshRecordAsync(ct).ConfigureAwait(false);
        if (!_replaying) await SeedSessionBestAsync(key, ct).ConfigureAwait(false);
        if (cached is { Count: > 0 })
        {
            // The cached map belongs to the current record; it is recomputed only when the record changes.
            _corners = cached;
            _cornerSource = _record;
        }
        else
        {
            await UpdateCornersAsync(ct).ConfigureAwait(false);
        }

        UseReference(await ResolveReferenceAsync(ct).ConfigureAwait(false));
        SetDelta(new LiveDelta(null, null, _choice), immediate: true);
    }

    // Consumer thread. At most one line per 5 s, so a key flipping on every frame cannot flood the log.
    private void OnLapDiscarded(string reason)
    {
        var now = clock.UtcNow;
        if (now - _discardLoggedAt < TimeSpan.FromSeconds(5))
        {
            _discardsSuppressed++;
            return;
        }

        logger.LogInformation("Lap discarded: {Reason} ({Suppressed} more since the last note)", reason, _discardsSuppressed);
        _discardLoggedAt = now;
        _discardsSuppressed = 0;
    }

    private async Task OnLapAsync(RecordedLap lap, bool replaying, CancellationToken ct)
    {
        var reference = _reference; // the reference the lap was driven against
        var qualifies = lap.Coverage >= AnalysisCoverage;

        long? lapId = null;
        StoredLap? stored = null;
        if (!replaying)
        {
            try
            {
                lapId = await store.SaveLapAsync(lap, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsStoreFailure(ex))
            {
                logger.LogWarning(ex, "Could not save lap {Lap}; live analysis continues", lap.Number);
            }

            if (lapId is { } id) stored = await TryGetLapAsync(id, ct).ConfigureAwait(false);
        }

        logger.LogInformation(
            "Lap {Lap} recorded: {Time:F3} s, coverage {Coverage:P0}, valid {Valid}, pit {Pit}, partial {Partial}, saved as {LapId}",
            lap.Number, lap.LapTimeSeconds, lap.Coverage, lap.Valid, lap.Pit, lap.Partial,
            replaying ? "(replay, not saved)" : lapId?.ToString() ?? "(not saved)");

        // The session best follows the stored session; without one, the same continuity rule applies in memory (R12: the
        // same key always continues, another key only within the 5-minute window).
        var now = clock.UtcNow;
        var newSession = false;
        if (stored is not null)
        {
            if (_sessionId != stored.SessionId)
            {
                newSession = _sessionId is not null;
                if (newSession) _sessionBest = null;
                _sessionId = stored.SessionId;
                await MergeStoredSessionBestAsync(stored.SessionId, stored.Id, ct).ConfigureAwait(false);
            }
        }
        else if (_lastLapAt is { } previous && _lastLapKey is { } previousKey
                 && !SessionContinuity.Continues(previousKey, previous, lap.Session, now))
        {
            newSession = true;
            _sessionBest = null;
            _sessionId = null;
        }

        _lastLapAt = now;
        _lastLapKey = lap.Session;
        if (newSession)
        {
            // Driven in a new session: the previous session's best was never its reference.
            if (UseReference(await ResolveReferenceAsync(ct).ConfigureAwait(false))) Raise();
            reference = _reference;
        }

        if (qualifies && !lap.Pit && !lap.Partial)
        {
            _trackLength = Math.Max(_trackLength ?? 0, lap.TrackLength);
            var candidate = new RefLap(lapId, lap.LapTimeSeconds, lap.Valid, lap.Points);
            if (IsBetter(candidate, _sessionBest)) _sessionBest = candidate;
        }

        if (lapId is not null) await RefreshRecordAsync(ct).ConfigureAwait(false);
        await UpdateCornersAsync(ct).ConfigureAwait(false);

        if (qualifies)
        {
            var corners = _corners;
            IReadOnlyList<CornerComparison> top = [];
            double? diff = null;
            if (reference is not null)
            {
                diff = lap.LapTimeSeconds - reference.LapTime;
                top = analyzer.Compare(lap.Points, reference.Points, corners).Corners
                    .Where(c => c.TimeLossSeconds > 0)
                    .Take(MaxTopLosses)
                    .ToList();
            }

            _lastSummary = new LapSummary(stored, lap.Number, lap.LapTimeSeconds, diff, top, corners);
            Raise();
        }

        var next = await ResolveReferenceAsync(ct).ConfigureAwait(false);
        if (!ReferenceEquals(next, _reference))
        {
            UseReference(next);
            SetDelta(new LiveDelta(null, null, _choice), immediate: true);
        }
    }

    private async Task ApplyReferenceAsync(ReferenceChoice choice, CancellationToken ct)
    {
        _choice = choice;
        if (_track is null)
        {
            // No game/track/car yet: keep it until the first frame loads the track, then persist and apply it there.
            _pendingChoice = choice;
            SetDelta(new LiveDelta(null, null, choice), immediate: true);
            return;
        }

        await PersistChoiceAsync(choice, ct).ConfigureAwait(false);
        UseReference(await ResolveReferenceAsync(ct).ConfigureAwait(false));
        SetDelta(new LiveDelta(null, null, choice), immediate: true);
    }

    private async Task PersistChoiceAsync(ReferenceChoice choice, CancellationToken ct)
    {
        if (_track is not { } t || _replaying) return;
        try
        {
            await store.SetReferenceAsync(t.Game, t.Track, t.Car, choice, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not save the reference choice; it applies for this run only");
        }
    }

    /// <summary>On track load: the latest stored session that this key continues seeds the session best.</summary>
    private async Task SeedSessionBestAsync(SessionKey key, CancellationToken ct)
    {
        try
        {
            var sessions = await store.GetSessionsAsync(ct).ConfigureAwait(false);
            var last = sessions.FirstOrDefault(s => s.Game == key.Game && s.Track == key.Track && s.Car == key.Car
                                                    && (key.IsNewSessionMarker || s.SessionType == key.SessionType));
            if (last is null || !SessionContinuity.Continues(last, key, clock.UtcNow)) return;
            _sessionId = last.Id;
            _lastLapAt = last.LastLapAt;
            _lastLapKey = new SessionKey(last.Driver, last.LastStartUnix ?? 0, last.Game, last.Track, last.Car, last.SessionType);
            await MergeStoredSessionBestAsync(last.Id, null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not read the stored session of {Track}/{Car}", key.Track, key.Car);
        }
    }

    /// <summary>Takes the stored session's best lap when it beats the in-memory one (<paramref name="skipLapId"/>: the lap being added).</summary>
    private async Task MergeStoredSessionBestAsync(long sessionId, long? skipLapId, CancellationToken ct)
    {
        try
        {
            var best = await store.GetSessionBestAsync(sessionId, ct).ConfigureAwait(false);
            if (best is null || best.Id == skipLapId || best.Id == _sessionBest?.LapId) return;
            var points = await PointsAsync(best.Id, ct).ConfigureAwait(false);
            if (points.Count < 2) return;
            var seeded = new RefLap(best.Id, best.LapTimeSeconds, best.Valid, points);
            if (IsBetter(seeded, _sessionBest)) _sessionBest = seeded;
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not read the best lap of stored session {SessionId}", sessionId);
        }
    }

    // ---------------------------------------------------------------- references and corners

    private async Task RefreshRecordAsync(CancellationToken ct)
    {
        if (_track is not { } t) return;
        try
        {
            var record = await store.GetRecordAsync(t.Game, t.Track, t.Car, ct).ConfigureAwait(false);
            if (record is null)
            {
                _record = null;
                return;
            }

            if (_record?.LapId == record.Id) return;
            var points = await PointsAsync(record.Id, ct).ConfigureAwait(false);
            _record = points.Count >= 2 ? new RefLap(record.Id, record.LapTimeSeconds, record.Valid, points) : null;
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not read the record of {Track}/{Car}", t.Track, t.Car);
        }
    }

    /// <summary>Corner map from the record of track+car, else from the session best; recomputed only when that lap changes.</summary>
    private async Task UpdateCornersAsync(CancellationToken ct)
    {
        var source = _record ?? _sessionBest;
        if (source is null || SameLap(source, _cornerSource)) return;

        // A new list: summaries already published keep the list (and numbering) they were computed with.
        _corners = CornerDetector.Detect(source.Points);
        _cornerSource = source;

        if (_replaying || !ReferenceEquals(source, _record) || _track is not { } t) return;
        try
        {
            var length = _trackLength ?? TrackLengthOf(source.Points);
            await store.SaveTrackAsync(t.Game, t.Track, t.Car, length, _corners, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not save the corner map of {Track}/{Car}", t.Track, t.Car);
        }
    }

    private async Task<RefLap?> ResolveReferenceAsync(CancellationToken ct)
    {
        var choice = _choice;
        switch (choice.Kind)
        {
            case ReferenceKind.SessionBest:
                return _sessionBest;
            case ReferenceKind.Record:
                // Laps not in the store (replay, failing store) still count.
                return IsBetter(_sessionBest, _record) ? _sessionBest : _record;
            default:
                if (choice.LapId is not { } id) return null;
                if (_sessionBest?.LapId == id) return _sessionBest;
                if (_record?.LapId == id) return _record;
                if (_reference?.LapId == id) return _reference;
                try
                {
                    var lap = await store.GetLapAsync(id, ct).ConfigureAwait(false);
                    if (lap is null) return null;
                    var points = await PointsAsync(id, ct).ConfigureAwait(false);
                    return points.Count >= 2 ? new RefLap(id, lap.LapTimeSeconds, lap.Valid, points) : null;
                }
                catch (Exception ex) when (IsStoreFailure(ex))
                {
                    logger.LogWarning(ex, "Could not read reference lap {LapId}", id);
                    return null;
                }
        }
    }

    private async Task<IReadOnlyList<LapPoint>> PointsAsync(long lapId, CancellationToken ct)
    {
        if (_points.TryGetValue(lapId, out var cached)) return cached;
        var points = await store.GetPointsAsync(lapId, ct).ConfigureAwait(false);
        if (points.Count >= 2) _points[lapId] = points;
        return points;
    }

    private async Task<StoredLap?> TryGetLapAsync(long lapId, CancellationToken ct)
    {
        try
        {
            return await store.GetLapAsync(lapId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsStoreFailure(ex))
        {
            logger.LogWarning(ex, "Could not read back saved lap {LapId}", lapId);
            return null;
        }
    }

    /// <summary>Makes <paramref name="reference"/> the active reference and publishes it; true when it changed.</summary>
    /// <remarks>Callers raise <see cref="Changed"/> (most reset the delta right after, which raises).</remarks>
    private bool UseReference(RefLap? reference)
    {
        if (ReferenceEquals(reference, _reference)) return false;
        _reference = reference;
        _referenceLap = reference is null
            ? null
            : new ReferenceLapInfo(reference.LapId, reference.LapTime, reference.Valid, reference.Points);
        return true;
    }

    // ---------------------------------------------------------------- delta

    private void UpdateDelta(PlayerTelemetry frame)
    {
        var choice = _choice;
        if (_reference is not { } reference
            || frame.LapDistance is not { } distance
            || frame.CurrentLapTime is not { } time
            || ReferenceTimeAt(reference, distance, time) is not { } referenceTime)
        {
            SetDelta(new LiveDelta(null, null, choice), immediate: false);
            return;
        }

        var delta = time - referenceTime;
        SetDelta(new LiveDelta(delta, reference.LapTime + delta, choice), immediate: false);
    }

    /// <summary>Publishes a delta; <see cref="Changed"/> at most every 100 ms unless <paramref name="immediate"/>.</summary>
    private void SetDelta(LiveDelta next, bool immediate)
    {
        lock (_gate)
        {
            if (_delta == next && !immediate) return;
            _delta = next;
        }

        var now = clock.UtcNow;
        if (!immediate && _lastDeltaRaise is { } last && now - last < DeltaInterval) return;
        _lastDeltaRaise = now;
        Raise();
    }

    /// <summary>Reference time interpolated at <paramref name="distance"/>; null when the reference has no time data there.</summary>
    private static double? ReferenceTimeAt(RefLap reference, double distance, double lapTime)
    {
        var points = reference.Points;
        var n = points.Count;
        var length = TrackLengthOf(points);
        if (!(length > 0)) return null;

        // Lap time already reset but the distance not yet wrapped: the car is at the start line.
        if (distance > 0.9 * length && lapTime < 0.1 * reference.LapTime) distance = 0;

        // Distance already wrapped but the lap time not yet reset: the car is at the finish line.
        else if (distance < 0.1 * length && lapTime > 0.9 * reference.LapTime) distance = length;
        distance = Math.Clamp(distance, 0, length);

        var x = distance / length * n;
        var i = Math.Min((int)Math.Floor(x), n - 1);
        var t0 = points[i].Time;
        var t1 = i + 1 < n ? points[i + 1].Time : reference.LapTime;
        var t = t0 + (t1 - t0) * (x - i);
        return double.IsFinite(t) ? t : null;
    }

    /// <summary>Point i sits at i * L / n, so L follows from the last point.</summary>
    private static double TrackLengthOf(IReadOnlyList<LapPoint> points)
        => points[^1].Distance * points.Count / (points.Count - 1.0);

    // ---------------------------------------------------------------- helpers

    /// <summary>R4: a valid lap beats an invalid one, then the faster lap wins.</summary>
    private static bool IsBetter(RefLap? candidate, RefLap? current)
    {
        if (candidate is null) return false;
        if (current is null) return true;
        if (candidate.Valid != current.Valid) return candidate.Valid;
        return candidate.LapTime < current.LapTime;
    }

    private static bool SameLap(RefLap a, RefLap? b)
        => ReferenceEquals(a, b) || (a.LapId is { } id && b?.LapId == id);

    private static bool IsStoreFailure(Exception ex)
        => ex is InvalidOperationException or DbException or IOException or ArgumentException or UnauthorizedAccessException
              or InvalidDataException or JsonException; // unreadable points blob or corner map

    private void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A TelemetryService.Changed handler failed");
        }
    }

    private sealed record RefLap(long? LapId, double LapTime, bool Valid, IReadOnlyList<LapPoint> Points);

    private abstract record Item;

    private sealed record FrameItem(SessionKey Session, PlayerTelemetry Frame, double? TrackLength, bool Replaying) : Item;

    private sealed record ReferenceItem(ReferenceChoice Choice, TaskCompletionSource Done) : Item;
}
