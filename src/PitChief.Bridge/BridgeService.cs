using System.Threading.Channels;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.SimHub;

namespace PitChief.Bridge;

/// <summary>Counters for diagnostics and for "no MQTT since CrewChief launched" checks.</summary>
/// <param name="MqttMessagesPerSecond">Messages received in the last second (sliding window, by <see cref="IClock"/>).</param>
/// <param name="LastMqttAt">Clock time of the latest MQTT message (valid or not); null before the first.</param>
/// <param name="LastTickCount">Latest shared-memory <c>TickCount</c>; null while the region is unavailable.</param>
/// <param name="ParseErrors">MQTT messages the telemetry parser rejected.</param>
/// <param name="MqttMessagesTotal">All MQTT messages received since the service was created.</param>
public sealed record BridgeStats(
    double MqttMessagesPerSecond,
    DateTimeOffset? LastMqttAt,
    long? LastTickCount,
    int ParseErrors,
    long MqttMessagesTotal)
{
    /// <summary>SimHub updates received in the last second.</summary>
    public double SnapshotsPerSecond { get; init; }

    public long SnapshotsTotal { get; init; }

    public DateTimeOffset? LastSnapshotAt { get; init; }

    /// <summary>SimHub responses the parser did not recognise.</summary>
    public long ParseFailures { get; init; }
}

/// <summary>
/// Ties the embedded broker, the shared-memory poll, the radio log and the race-state builder together.
/// </summary>
/// <remarks>
/// All input (broker callback, 100 ms shared-memory poll, <see cref="IBridgeInput"/> calls) only enqueues onto one
/// channel. A single consumer loop drains it, so <see cref="RaceStateBuilder"/> and <see cref="RadioLog"/> are never
/// touched concurrently, and delivers states to subscribers (rate-limited per subscriber, latest state wins).
/// Subscriber callbacks therefore run on that loop: they must be fast and marshal to their own thread.
/// During a replay (<see cref="BeginReplay"/>) live input is ignored and only the replay input is processed.
/// </remarks>
public sealed class BridgeService(
    MqttBrokerHost broker,
    ISharedMemorySource shm,
    RaceStateBuilder builder,
    RadioLog radio,
    IClock clock,
    ISimDataSource? source = null) : IRaceStateStream, IBridgeInput, IHeartbeatSource, IAsyncDisposable
{
    /// <summary>A SimHub update travelling through the queue.</summary>
    /// <param name="Replayed">From a replay: processed while replaying, never recorded.</param>
    private sealed record SimHubItem(string GameData, string? Leaderboard, DateTimeOffset ReceivedAt, bool Replayed);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(1);

    /// <summary>A shared-memory read (null snapshot = region unavailable) travelling through the queue.</summary>
    /// <param name="Replayed">From a replay: processed normally but never fed to the heartbeat.</param>
    private sealed record SharedMemoryItem(CrewChiefSharedSnapshot? Snapshot, bool Replayed);

    /// <summary>A broker message from a replay.</summary>
    private sealed record ReplayedMqttItem(MqttInbound Inbound);

    /// <summary>Marks the start of a replay: the consumer clears race state and radio log when it reaches it.</summary>
    private sealed class ReplayResetItem
    {
        public static readonly ReplayResetItem Instance = new();
    }

    private int _replaying;
    private ReplayInput? _replayInput;

    private readonly Channel<object> _queue = Channel.CreateUnbounded<object>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly BridgeHeartbeat _heartbeat = new();

    // Serialises processing: the consumer loop and the synchronous test hook never run it concurrently.
    private readonly object _processGate = new();

    private readonly object _subscribersGate = new();
    private Subscriber[] _subscribers = [];

    private readonly object _statsGate = new();
    private readonly Queue<DateTimeOffset> _recentMqtt = new();
    private DateTimeOffset? _lastMqttAt;
    private long _mqttTotal;
    private int _parseErrors;
    private long? _lastTickCount;
    private readonly Queue<DateTimeOffset> _recentSnapshots = new();
    private DateTimeOffset? _lastSnapshotAt;
    private long _snapshotsTotal;
    private long _parseFailures;

    private readonly object _lifecycleGate = new();
    private CancellationTokenSource? _cts;
    private Task[] _loops = [];
    private bool _started;
    private bool _disposed;

    // Written by the consumer only; read by Current from any thread.
    private RaceState _published = RaceState.Empty;
    private bool _publishedInSession;

    /// <summary>The latest state, with <see cref="RaceState.InSession"/> evaluated against the clock now.</summary>
    public RaceState Current
    {
        get
        {
            var state = Volatile.Read(ref _published);
            var inSession = state.LastTelemetryAt is { } at && clock.UtcNow - at <= RaceStateBuilder.InSessionWindow;
            return inSession == state.InSession ? state : state with { InSession = inSession };
        }
    }

    private SessionRecorder? _recorder;

    /// <summary>
    /// When set and recording, every input (MQTT and shared memory, including null snapshots) is also forwarded to it.
    /// The recorder only enqueues onto its own channel, so this stays cheap on the broker's hot path.
    /// </summary>
    public SessionRecorder? Recorder
    {
        get => Volatile.Read(ref _recorder);
        set => Volatile.Write(ref _recorder, value);
    }

    /// <summary>
    /// The latest shared-memory read; null while CrewChief's region is unavailable. Unlike <see cref="RaceState.CrewChief"/>,
    /// which keeps the last snapshot seen, this goes back to null when the region disappears.
    /// </summary>
    public CrewChiefSharedSnapshot? SharedMemory => _heartbeat.Snapshot;

    public long? TickCount => _heartbeat.TickCount;

    public bool TickExpected => _heartbeat.TickExpected;

    public BridgeStats Stats
    {
        get
        {
            lock (_statsGate)
            {
                PruneRate(clock.UtcNow);
                return new BridgeStats(
                    _recentMqtt.Count / RateWindow.TotalSeconds,
                    _lastMqttAt,
                    _lastTickCount,
                    Volatile.Read(ref _parseErrors),
                    _mqttTotal)
                {
                    SnapshotsPerSecond = _recentSnapshots.Count / RateWindow.TotalSeconds,
                    SnapshotsTotal = _snapshotsTotal,
                    LastSnapshotAt = _lastSnapshotAt,
                    ParseFailures = Interlocked.Read(ref _parseFailures),
                };
            }
        }
    }

    /// <summary>What the SimHub source can deliver now (Unavailable without a source).</summary>
    public SimSourceState SourceState => source?.State ?? SimSourceState.Unavailable;

    /// <summary>How often SimHub's data changes, as detected by the source.</summary>
    public double? SourceHz => source?.UpdateHz;

    public TimeSpan? SourceLatency => source?.LastLatency;

    /// <summary>
    /// Starts the broker, the shared-memory poll and the consumer loop. <paramref name="ct"/> only covers the broker
    /// start; the loops live until <see cref="DisposeAsync"/>. A failed start leaves the service startable again.
    /// </summary>
    public async Task StartAsync(int preferredPort, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        CancellationTokenSource cts;
        lock (_lifecycleGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                throw new InvalidOperationException("The bridge has already been started.");
            _started = true;
            cts = _cts = new CancellationTokenSource();
            _loops =
            [
                Task.Run(() => RunConsumerAsync(cts.Token), CancellationToken.None),
                Task.Run(() => RunPollAsync(cts.Token), CancellationToken.None),
            ];
        }

        broker.MessageReceived += OnMqtt;
        if (source is not null) source.RawResponse += OnSimHub;
        try
        {
            await broker.StartAsync(preferredPort, ct).ConfigureAwait(false);
            if (source is not null) await source.StartAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            broker.MessageReceived -= OnMqtt;
            if (source is not null) source.RawResponse -= OnSimHub;
            Task[] loops;
            lock (_lifecycleGate)
            {
                loops = _loops;
                _loops = [];
                _cts = null;
                _started = false;
            }

            await cts.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(loops).ConfigureAwait(false);
            cts.Dispose();
            throw;
        }
    }

    public IDisposable Subscribe(Action<RaceState> onState, double maxHz)
    {
        ArgumentNullException.ThrowIfNull(onState);

        var subscriber = new Subscriber(this, onState, IntervalFor(maxHz));
        lock (_subscribersGate)
            _subscribers = [.. _subscribers, subscriber];
        return subscriber;
    }

    /// <summary>True between <see cref="BeginReplay"/> and <see cref="EndReplay"/>; live input is ignored meanwhile.</summary>
    public bool IsReplaying => Volatile.Read(ref _replaying) == 1;

    /// <summary>
    /// Switches the bridge to a replay: clears the race state (including the fuel strategy) and the radio log - so
    /// replayed phrases are not deduplicated against live ones - and ignores live input (broker messages and the
    /// shared-memory poll; neither processed nor recorded) until <see cref="EndReplay"/>. The heartbeat is cleared and
    /// stays fed by live input only, so replayed ticks never reach the watchdog. Returns the input the replay must
    /// feed: it goes through normal processing but never to <see cref="Recorder"/>. Call <see cref="EndReplay"/> in a
    /// <c>finally</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A replay is already running.</exception>
    public IBridgeInput BeginReplay()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        if (Interlocked.Exchange(ref _replaying, 1) == 1)
            throw new InvalidOperationException("A replay is already running.");

        _heartbeat.Update(null);
        lock (_statsGate) _lastTickCount = null;
        _queue.Writer.TryWrite(ReplayResetItem.Instance);
        return _replayInput ??= new ReplayInput(this);
    }

    /// <summary>Resumes live input after a replay. Safe to call when no replay runs.</summary>
    public void EndReplay()
    {
        Interlocked.Exchange(ref _replaying, 0);
    }

    /// <summary>Enqueues a broker message. Cheap and thread-safe; never throws. Ignored while replaying.</summary>
    public void OnMqtt(MqttInbound inbound)
    {
        if (inbound is null || Volatile.Read(ref _disposed) || IsReplaying) return;

        CountMqtt();
        _queue.Writer.TryWrite(inbound);
        Recorder?.OnMqtt(inbound);
    }

    /// <summary>Enqueues one shared-memory read. Cheap and thread-safe; never throws. Ignored while replaying.</summary>
    public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
    {
        if (Volatile.Read(ref _disposed) || IsReplaying) return;
        _queue.Writer.TryWrite(new SharedMemoryItem(snapshot, Replayed: false));
        Recorder?.OnSharedMemory(snapshot);
    }

    /// <summary>Enqueues one SimHub update. Cheap and thread-safe; never throws. Ignored while replaying.</summary>
    public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
    {
        if (gameData is null || Volatile.Read(ref _disposed) || IsReplaying) return;

        CountSnapshot();
        _queue.Writer.TryWrite(new SimHubItem(gameData, leaderboard, receivedAt, Replayed: false));
        Recorder?.OnSimHub(gameData, leaderboard, receivedAt);
    }

    private void CountSnapshot()
    {
        var now = clock.UtcNow;
        lock (_statsGate)
        {
            _snapshotsTotal++;
            _lastSnapshotAt = now;
            _recentSnapshots.Enqueue(now);
            PruneRate(now);
        }
    }

    private void CountMqtt()
    {
        var now = clock.UtcNow;
        lock (_statsGate)
        {
            _mqttTotal++;
            _lastMqttAt = now;
            _recentMqtt.Enqueue(now);
            PruneRate(now);
        }
    }

    /// <summary>Input handed to the replayer: normal processing, no recorder, accepted only while replaying.</summary>
    private sealed class ReplayInput(BridgeService owner) : IBridgeInput
    {
        public void OnMqtt(MqttInbound inbound)
        {
            if (inbound is null || Volatile.Read(ref owner._disposed) || !owner.IsReplaying) return;
            owner.CountMqtt();
            owner._queue.Writer.TryWrite(new ReplayedMqttItem(inbound));
        }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
        {
            if (Volatile.Read(ref owner._disposed) || !owner.IsReplaying) return;
            owner._queue.Writer.TryWrite(new SharedMemoryItem(snapshot, Replayed: true));
        }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
        {
            if (gameData is null || Volatile.Read(ref owner._disposed) || !owner.IsReplaying) return;
            owner.CountSnapshot();
            owner._queue.Writer.TryWrite(new SimHubItem(gameData, leaderboard, receivedAt, Replayed: true));
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task[] loops;
        lock (_lifecycleGate)
        {
            if (_disposed) return;
            _disposed = true;
            cts = _cts;
            loops = _loops;
            _cts = null;
            _loops = [];
        }

        broker.MessageReceived -= OnMqtt;
        if (source is not null) source.RawResponse -= OnSimHub;
        _queue.Writer.TryComplete();
        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(loops).ConfigureAwait(false);
            cts.Dispose();
        }

        await broker.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronously drains the queue on the calling thread and delivers any due (including trailing) states.
    /// The consumer loop runs exactly this; tests call it instead of starting the loop, with a fake clock.
    /// </summary>
    internal void ProcessPending()
    {
        lock (_processGate)
        {
            while (_queue.Reader.TryRead(out var item))
                Process(item);
            FlushDue();
        }
    }

    private async Task RunConsumerAsync(CancellationToken ct)
    {
        var reader = _queue.Reader;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ProcessPending();

                // Wake up for a trailing delivery even when no further input arrives.
                var wait = NextFlushDelay();
                using var wake = wait is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (wake is not null && wait is { } delay) wake.CancelAfter(delay);
                try
                {
                    if (!await reader.WaitToReadAsync(wake?.Token ?? ct).ConfigureAwait(false))
                        break;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Trailing-delivery wake-up; loop around and flush.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
    }

    private async Task RunPollAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            do
            {
                CrewChiefSharedSnapshot? snapshot = null;
                try
                {
                    snapshot = shm.TryRead();
                }
                catch
                {
                    // TryRead is specified not to throw; treat a surprise as "region unavailable".
                }

                OnSharedMemory(snapshot);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
    }

    private void Process(object item)
    {
        try
        {
            switch (item)
            {
                // Live input still queued when a replay began is dropped as well.
                case MqttInbound inbound when !IsReplaying:
                    ProcessMqtt(inbound);
                    break;
                case ReplayedMqttItem replayed:
                    ProcessMqtt(replayed.Inbound);
                    break;
                case SimHubItem { Replayed: true } simHub:
                    ProcessSimHub(simHub);
                    break;
                case SimHubItem simHub when !IsReplaying:
                    ProcessSimHub(simHub);
                    break;
                case SharedMemoryItem { Replayed: true } shared:
                    ProcessSharedMemory(shared.Snapshot, live: false);
                    break;
                case SharedMemoryItem shared when !IsReplaying:
                    ProcessSharedMemory(shared.Snapshot, live: true);
                    break;
                case ReplayResetItem:
                    ResetForReplay();
                    break;
            }
        }
        catch
        {
            // One bad item must not kill the consumer loop.
        }
    }

    private void ProcessMqtt(MqttInbound inbound)
    {
        if (!TelemetryMessageParser.TryParse(inbound, out var message))
        {
            Interlocked.Increment(ref _parseErrors);
            return;
        }

        Publish(builder.Apply(message));
    }

    // NoGame changes nothing: InSession ages out by the clock as with any pause in the data.
    private void ProcessSimHub(SimHubItem item)
    {
        var result = SimHubParser.Parse(item.GameData, item.Leaderboard, item.ReceivedAt);
        if (result.Kind == SimHubParseKind.Unrecognized) Interlocked.Increment(ref _parseFailures);
        if (result.Snapshot is { } snapshot) Publish(builder.Apply(snapshot));
    }

    private void ResetForReplay()
    {
        radio.Clear();
        Publish(builder.Reset());
    }

    private void ProcessSharedMemory(CrewChiefSharedSnapshot? snapshot, bool live)
    {
        if (live)
        {
            _heartbeat.Update(snapshot);
            lock (_statsGate) _lastTickCount = snapshot?.TickCount;
        }

        if (snapshot is not null)
        {
            radio.Ingest(snapshot);
            Publish(builder.Apply(snapshot));
            return;
        }

        // No state change, but telemetry may have aged out of the session window: tell subscribers.
        var current = builder.Current;
        if (current.InSession != _publishedInSession)
            Publish(current);
    }

    private void Publish(RaceState state)
    {
        Volatile.Write(ref _published, state);
        _publishedInSession = state.InSession;

        var now = clock.UtcNow;
        foreach (var subscriber in Volatile.Read(ref _subscribers))
            subscriber.Offer(state, now);
    }

    private void FlushDue()
    {
        var now = clock.UtcNow;
        foreach (var subscriber in Volatile.Read(ref _subscribers))
            subscriber.FlushIfDue(now);
    }

    private TimeSpan? NextFlushDelay()
    {
        var now = clock.UtcNow;
        TimeSpan? soonest = null;
        foreach (var subscriber in Volatile.Read(ref _subscribers))
        {
            if (subscriber.TimeUntilPendingDue(now) is not { } due) continue;
            if (soonest is null || due < soonest) soonest = due;
        }

        return soonest is { } s ? TimeSpan.FromTicks(Math.Max(s.Ticks, TimeSpan.TicksPerMillisecond)) : null;
    }

    private void PruneRate(DateTimeOffset now)
    {
        while (_recentMqtt.TryPeek(out var oldest) && now - oldest >= RateWindow)
            _recentMqtt.Dequeue();
        while (_recentSnapshots.TryPeek(out var oldest) && now - oldest >= RateWindow)
            _recentSnapshots.Dequeue();
    }

    private static TimeSpan IntervalFor(double maxHz)
    {
        if (!(maxHz > 0)) return TimeSpan.Zero;
        var ticks = (long)(TimeSpan.TicksPerSecond / maxHz);
        return TimeSpan.FromTicks(Math.Max(ticks, 0));
    }

    private void Remove(Subscriber subscriber)
    {
        lock (_subscribersGate)
            _subscribers = [.. _subscribers.Where(s => !ReferenceEquals(s, subscriber))];
    }

    /// <summary>One subscription. Delivery state is touched only by the consumer; <see cref="Dispose"/> from anywhere.</summary>
    private sealed class Subscriber(BridgeService owner, Action<RaceState> callback, TimeSpan minInterval) : IDisposable
    {
        private DateTimeOffset? _lastDelivery;
        private RaceState? _pending;
        private volatile bool _disposed;

        public void Offer(RaceState state, DateTimeOffset now)
        {
            if (_disposed) return;
            if (IsDue(now)) Deliver(state, now);
            else _pending = state;
        }

        public void FlushIfDue(DateTimeOffset now)
        {
            if (_disposed || _pending is not { } state || !IsDue(now)) return;
            Deliver(state, now);
        }

        /// <summary>Time until the pending state may be delivered; null when nothing is pending.</summary>
        public TimeSpan? TimeUntilPendingDue(DateTimeOffset now)
        {
            if (_disposed || _pending is null || _lastDelivery is not { } last) return null;
            var remaining = last + minInterval - now;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        public void Dispose()
        {
            _disposed = true;
            owner.Remove(this);
        }

        private bool IsDue(DateTimeOffset now) =>
            minInterval == TimeSpan.Zero || _lastDelivery is not { } last || now - last >= minInterval;

        private void Deliver(RaceState state, DateTimeOffset now)
        {
            _pending = null;
            _lastDelivery = now;
            try
            {
                callback(state);
            }
            catch
            {
                // A faulty subscriber must not affect the others or the loop.
            }
        }
    }
}
