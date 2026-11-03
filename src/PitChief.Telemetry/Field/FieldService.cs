using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.Telemetry.Storage;

namespace PitChief.Telemetry.Field;

/// <summary>
/// Records every rival's laps (<see cref="FieldRecorder"/>), saves them to the store in batches and keeps the live
/// standings (<see cref="Current"/>).
/// </summary>
/// <remarks>
/// Threading: the stream callback only enqueues (it runs on the bridge consumer thread); one consumer task owns the
/// recorder, the session's laps and the store calls. Laps are saved every <see cref="BatchInterval"/> or
/// <see cref="BatchLaps"/> laps, whichever first, and when the session changes or the service stops; a failed save is
/// logged and dropped (the live view keeps the laps). During a replay nothing is saved. The view is rebuilt at most once
/// per <see cref="ViewInterval"/> of snapshot time (a new session publishes at once). Sectors: the game's when it gives them (LMU), the
/// sector clock's when not (AC); the player's from their own telemetry.
/// </remarks>
public sealed class FieldService(
    IRaceStateStream stream,
    Func<bool> isReplaying,
    ITelemetryStore store,
    IClock clock,
    ILogger<FieldService> logger) : IFieldService
{
    public const int BatchLaps = 50;
    public static readonly TimeSpan BatchInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ViewInterval = TimeSpan.FromMilliseconds(250);

    private const double SameTime = 0.0005;

    private readonly Channel<Item> _queue = Channel.CreateUnbounded<Item>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly CancellationTokenSource _cts = new();

    // Stream callback thread / lifecycle.
    private SimSnapshot? _lastSnapshot;
    private IDisposable? _subscription;
    private Task? _consumer;
    private int _disposed;
    private int _queued;

    private volatile StandingsView _current = StandingsView.Empty;

    // Consumer only.
    private readonly FieldRecorder _recorder = new(new SectorBoundaries());
    private readonly Dictionary<string, List<FieldLap>> _laps = [];
    private readonly List<FieldLap> _pending = [];
    private DateTimeOffset? _pendingSince;
    private SessionKey? _session;
    private DateTimeOffset? _publishedAt;
    private Item? _unpublished;
    private SectorTimes _playerBest = SectorTimes.Empty;
    private readonly GapTimer _gaps = new();
    private int? _playerCompleted;
    private double? _playerLastLap;
    private PendingLap? _playerPending;

    private sealed record Item(SessionKey Key, SimSnapshot Snapshot, bool Replaying);

    public StandingsView Current => _current;

    public event Action? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (_consumer is not null) return Task.CompletedTask;
        _consumer = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
        Attach();
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _subscription?.Dispose();
        _queue.Writer.TryComplete();
        if (_consumer is not null)
        {
            try { await _consumer.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        else
        {
            await DrainAsync().ConfigureAwait(false);
        }

        await FlushAsync(all: true, CancellationToken.None).ConfigureAwait(false);
        _cts.Dispose();
    }

    // ---------------------------------------------------------------- test hooks

    /// <summary>Subscribes to the stream without starting the consumer task (tests drive it with <see cref="DrainAsync"/>).</summary>
    internal void Attach() => _subscription ??= stream.Subscribe(OnState, 0);

    /// <summary>Processes every queued item on the caller's thread. Never use together with <see cref="StartAsync"/>.</summary>
    internal async Task DrainAsync()
    {
        while (_queue.Reader.TryRead(out var item)) await ProcessAsync(item, CancellationToken.None).ConfigureAwait(false);
    }

    internal int QueueLength => Volatile.Read(ref _queued);

    // ---------------------------------------------------------------- stream thread

    private void OnState(RaceState state)
    {
        if (state.Session is not { } key || state.Snapshot is not { } snapshot) return;

        // Shared-memory updates repeat the same snapshot instance: each one is processed once.
        if (ReferenceEquals(snapshot, _lastSnapshot)) return;
        _lastSnapshot = snapshot;
        if (_queue.Writer.TryWrite(new Item(key, snapshot, isReplaying()))) Interlocked.Increment(ref _queued);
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
        Interlocked.Decrement(ref _queued);
        try
        {
            var newSession = _session != item.Key;
            if (newSession)
            {
                await FlushAsync(all: true, ct).ConfigureAwait(false);
                _recorder.Boundaries.Reset();
                _recorder.Reset();
                _laps.Clear();
                _playerBest = SectorTimes.Empty;
                _gaps.Reset();
                _playerCompleted = null;
                _playerLastLap = null;
                _playerPending = null;
                _session = item.Key;
            }

            if (item.Snapshot.Player?.LastSectors is { } mine) _playerBest = Min(_playerBest, mine);

            var finished = _recorder.OnSnapshot(item.Key, item.Snapshot);
            if (item.Snapshot.FieldKnown && item.Snapshot.Session.TrackLength is > 0 and var length)
            {
                var sampledAt = (item.Snapshot.PacketTime ?? item.Snapshot.ReceivedAt) - _recorder.Paused;
                foreach (var d in item.Snapshot.Drivers)
                    if (d.Lap is { } lapNo && d.LapDistance is { } distance) _gaps.Observe(d.Key, lapNo, distance, length, sampledAt);
            }

            foreach (var lap in finished)
            {
                if (!_laps.TryGetValue(lap.Driver.Key, out var list)) _laps[lap.Driver.Key] = list = [];
                list.Add(lap with { Path = [] });
                if (item.Replaying) continue;
                _pending.Add(lap);
                _pendingSince ??= clock.UtcNow;
            }

            TrackPlayerLap(item);
            await FlushAsync(all: false, ct).ConfigureAwait(false);

            if (item.Snapshot.FieldKnown || newSession) _unpublished = item;
            var now = item.Snapshot.ReceivedAt;
            if (_unpublished is { } latest && (newSession || _publishedAt is not { } at || now - at >= ViewInterval))
            {
                _current = Build(latest.Key, latest.Snapshot);
                _publishedAt = now;
                _unpublished = null;
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A store timeout surfaces as TaskCanceledException too: only our own shutdown may end the consumer.
            logger.LogError(ex, "Field update failed");
        }
    }

    /// <summary>
    /// The player's finished laps join their row (time, sectors) for the view and the sector comparison; they are never
    /// saved here (the player's laps are TelemetryService's, with all channels).
    /// </summary>
    private void TrackPlayerLap(Item item)
    {
        if (item.Snapshot.Player is not { } p) return;
        var at = item.Snapshot.ReceivedAt;
        if (p.CompletedLaps is { } done)
        {
            if (_playerCompleted is { } before && done == before + 1 && item.Snapshot.Drivers.FirstOrDefault(d => d.IsPlayer) is { } me)
            {
                // SimHub may raise the count a packet before the lap time: wait for the time to change (FieldRecorder.LateLapTime).
                _playerPending = new PendingLap(done, _playerLastLap, me, item.Key, at, p.InPitLane == true);
            }
            _playerCompleted = done;
        }

        if (_playerPending is { } pending)
        {
            var fresh = p.LastLapTime is > 0 && p.LastLapTime != pending.TimeBefore;
            if (fresh || at - pending.Since >= FieldRecorder.LateLapTime)
            {
                var time = fresh ? p.LastLapTime : null;
                var sectors = time is { } t && p.LastSectors.Total is { } total && Math.Abs(total - t) <= FieldRecorder.SectorTolerance
                    ? p.LastSectors
                    : SectorTimes.Empty;
                if (!_laps.TryGetValue(pending.Me.Key, out var list)) _laps[pending.Me.Key] = list = [];
                list.Add(new FieldLap(pending.Key, pending.Me, pending.Number, time, sectors, null,
                    pending.InPit ? FieldLapFlags.InLap : FieldLapFlags.None, []));
                _playerPending = null;
            }
        }
        _playerLastLap = p.LastLapTime;
    }

    /// <summary>The player's finished lap waiting for its lap time.</summary>
    private sealed record PendingLap(int Number, double? TimeBefore, DriverState Me, SessionKey Key, DateTimeOffset Since, bool InPit);

    /// <summary>Saves full batches now, the rest when <see cref="BatchInterval"/> has passed (or everything, <paramref name="all"/>).</summary>
    private async Task FlushAsync(bool all, CancellationToken ct)
    {
        while (_pending.Count >= BatchLaps) await SaveAsync(BatchLaps, ct).ConfigureAwait(false);
        if (_pending.Count > 0 && (all || clock.UtcNow - _pendingSince >= BatchInterval)) await SaveAsync(_pending.Count, ct).ConfigureAwait(false);
        if (_pending.Count == 0) _pendingSince = null;
    }

    private async Task SaveAsync(int count, CancellationToken ct)
    {
        var batch = _pending.GetRange(0, count);
        _pending.RemoveRange(0, count);
        _pendingSince = _pending.Count > 0 ? clock.UtcNow : null;
        try
        {
            await store.SaveFieldLapsAsync(batch, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "{Count} rival laps were not saved", batch.Count);
        }
    }

    // ---------------------------------------------------------------- view

    private StandingsView Build(SessionKey key, SimSnapshot snapshot)
    {
        var drivers = snapshot.FieldKnown ? snapshot.Drivers : _current.Rows.Select(r => r.Driver).ToList();
        var ordered = drivers.OrderBy(d => d.Position ?? int.MaxValue).ThenBy(d => d.GapToLeader ?? double.MaxValue).ToList();

        var sectors = ordered.Select(d => Sectors(d, snapshot.Player)).ToList();
        var sessionBest = new SectorTimes(
            sectors.Min(s => s.Best.S1), sectors.Min(s => s.Best.S2), sectors.Min(s => s.Best.S3));
        var bestLap = ordered.Select(d => d.BestLap)
            .Concat(_laps.Values.SelectMany(l => l).Where(l => !l.Flags.HasFlag(FieldLapFlags.Partial)).Select(l => l.LapTimeSeconds))
            .Where(t => t is > 0)
            .Min();

        var rows = new List<StandingsRow>(ordered.Count);
        var player = ordered.FirstOrDefault(d => d.IsPlayer);
        for (var i = 0; i < ordered.Count; i++)
        {
            var d = ordered[i];
            var (current, last, best) = sectors[i];
            var toLeader = ToLeader(ordered, i);
            double? interval = i == 0 ? null
                : i == 1 ? toLeader
                : _gaps.Behind(d.Key, ordered[i - 1].Key) ?? (toLeader is { } gap && ToLeader(ordered, i - 1) is { } ahead ? gap - ahead : null);
            var gained = d.StartPosition is { } start && d.Position is { } position ? start - position : 0;
            rows.Add(new StandingsRow(d, current, last, best,
                (Shade(last.S1, best.S1, sessionBest.S1), Shade(last.S2, best.S2, sessionBest.S2), Shade(last.S3, best.S3, sessionBest.S3)),
                interval, gained, _laps.TryGetValue(d.Key, out var laps) ? [.. laps] : []) { GapToLeader = toLeader, GapToPlayer = ToPlayer(d, player) });
        }

        return new StandingsView(key, rows, sessionBest == SectorTimes.Empty ? SectorTimes.Empty : sessionBest, bestLap);
    }

    private (SectorTimes Current, SectorTimes Last, SectorTimes Best) Sectors(DriverState d, PlayerTelemetry? player)
    {
        if (d.IsPlayer && player is not null)
        {
            // The game's player bests are the sectors of the best lap; the best of each sector can be on another lap.
            return (Or(player.CurrentSectors, d.CurrentSectors), Or(player.LastSectors, d.LastSectors),
                Min(Min(player.BestSectors, d.BestSectors), _playerBest));
        }

        var laps = _laps.TryGetValue(d.Key, out var list) ? list : [];
        var eligible = laps.Where(l => (l.Flags & (FieldLapFlags.Partial | FieldLapFlags.OutLap | FieldLapFlags.InLap)) == 0).ToList();
        var recordedBest = new SectorTimes(eligible.Min(l => l.Sectors.S1), eligible.Min(l => l.Sectors.S2), eligible.Min(l => l.Sectors.S3));
        return (Or(d.CurrentSectors, _recorder.CurrentSectors(d.Key)),
            Or(d.LastSectors, laps.LastOrDefault()?.Sectors ?? SectorTimes.Empty),
            Min(d.BestSectors, recordedBest));
    }

    /// <summary>Each sector's smaller known time.</summary>
    private static SectorTimes Min(SectorTimes a, SectorTimes b)
    {
        static double? One(double? x, double? y) => x is { } p && y is { } q ? Math.Min(p, q) : x ?? y;
        var s = new SectorTimes(One(a.S1, b.S1), One(a.S2, b.S2), One(a.S3, b.S3));
        return s == SectorTimes.Empty ? SectorTimes.Empty : s;
    }

    /// <summary>
    /// Timed from the cars' positions (<see cref="GapTimer"/>); until that is known, the game's gap to the leader, else the
    /// difference of the gaps to the player (AC gives only those). Null for the leader.
    /// </summary>
    private double? ToLeader(IReadOnlyList<DriverState> ordered, int i)
    {
        if (i == 0) return null;
        if (_gaps.Behind(ordered[i].Key, ordered[0].Key) is { } timed) return timed;
        if (ordered[i].GapToLeader is { } gap) return gap;
        static double? ToPlayer(DriverState d) => d.IsPlayer ? 0 : d.GapToPlayer;
        return ToPlayer(ordered[i]) is { } mine && ToPlayer(ordered[0]) is { } leader ? mine - leader : null;
    }

    /// <summary>Seconds to the player, negative = ahead, timed like <see cref="ToLeader"/>; else the game's; null for the player.</summary>
    private double? ToPlayer(DriverState d, DriverState? player)
    {
        if (d.IsPlayer) return null;
        if (player is not null && _gaps.Distance(d.Key) is { } mine && _gaps.Distance(player.Key) is { } theirs)
        {
            var timed = mine >= theirs ? -_gaps.Behind(player.Key, d.Key) : _gaps.Behind(d.Key, player.Key);
            if (timed is { } t) return t;
        }
        return d.GapToPlayer;
    }

    private static SectorTimes Or(SectorTimes first, SectorTimes fallback)
        => first.S1 is not null || first.S2 is not null || first.S3 is not null ? first
            : fallback == new SectorTimes(null, null, null) ? SectorTimes.Empty : fallback;

    private static SectorShade Shade(double? time, double? personalBest, double? sessionBest)
        => time is not { } t ? SectorShade.None
            : sessionBest is { } sb && t <= sb + SameTime ? SectorShade.SessionBest
            : personalBest is { } pb && t <= pb + SameTime ? SectorShade.PersonalBest
            : SectorShade.Slower;
}
