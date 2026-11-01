using PitChief.Bridge;
using PitChief.Bridge.Diagnostics;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Telemetry.Storage;

namespace PitChief.UI;

/// <summary>One poll of everything the diagnostics show.</summary>
/// <param name="BrokerRunning">The embedded broker listens.</param>
/// <param name="BrokerPort">Its port; 0 while not running.</param>
/// <param name="BrokerError">Why the broker did not start; null otherwise.</param>
/// <param name="Stats">MQTT and heartbeat counters.</param>
/// <param name="Session">Session of the latest telemetry message; null before the first.</param>
/// <param name="SharedMemory">Latest shared-memory read; null while CrewChief's region is unavailable.</param>
/// <param name="HeartbeatMoving">CrewChief's <c>TickCount</c> changed since the previous poll.</param>
/// <param name="WaitingForTelemetry">
/// <see cref="TelemetryWatch.NoTelemetryWarning"/> while the broker runs; shown as neutral info, since CrewChief also
/// reports a connected game (status 2) before any game runs. Always false without a broker (its error is shown instead).
/// </param>
/// <param name="Radio">The newest radio entries, newest first (at most <see cref="DiagnosticsMonitor.RadioEntryLimit"/>).</param>
/// <param name="TelemetryStore">State of the telemetry database (shown localized; the raw detail is in the log).</param>
public sealed record DiagnosticsReading(
    bool BrokerRunning,
    int BrokerPort,
    string? BrokerError,
    BridgeStats Stats,
    SessionKey? Session,
    CrewChiefSharedSnapshot? SharedMemory,
    bool HeartbeatMoving,
    bool WaitingForTelemetry,
    IReadOnlyList<RadioEntry> Radio,
    TelemetryStoreProblem TelemetryStore)
{
    /// <summary>CrewChief's shared-memory region exists, i.e. CrewChief runs with shared memory enabled.</summary>
    public bool CrewChiefOnline => SharedMemory is not null;
}

/// <summary>
/// Polls the bridge and the supervisor once per <see cref="PollInterval"/> (after <see cref="Start"/>), feeds
/// <see cref="TelemetryWatch"/> and publishes the result in <see cref="Current"/>. Tests call <see cref="Poll"/>
/// directly with a fake clock instead of starting the timer.
/// </summary>
/// <remarks><see cref="Changed"/> is raised on a thread-pool thread; subscribers marshal with <c>InvokeAsync</c>.</remarks>
public sealed class DiagnosticsMonitor : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    public const int RadioEntryLimit = 50;

    private readonly AppState _state;
    private readonly TelemetryBridge _bridge;
    private readonly TelemetryWatch _watch;
    private readonly ITelemetryStore _store;
    private readonly Lock _gate = new();
    private Timer? _timer;
    private long? _previousTick;
    private volatile DiagnosticsReading _current;
    private bool _disposed;

    public DiagnosticsMonitor(AppState state, TelemetryBridge bridge, IClock clock, ITelemetryStore store)
    {
        _state = state;
        _bridge = bridge;
        _store = store;
        _watch = new TelemetryWatch(clock);
        lock (_gate) _current = Read();
    }

    public event Action? Changed;

    public DiagnosticsReading Current => _current;

    /// <summary>Starts polling every <see cref="PollInterval"/>. Idempotent.</summary>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _timer ??= new Timer(_ => PollSafely(), null, PollInterval, PollInterval);
        }
    }

    /// <summary>Takes one reading now and raises <see cref="Changed"/>.</summary>
    public void Poll()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _current = Read();
        }

        RaiseChanged();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void PollSafely()
    {
        try
        {
            Poll();
        }
        catch (Exception)
        {
            // A diagnostics poll must never take the process down from a timer thread.
        }
    }

    private DiagnosticsReading Read()
    {
        var service = _bridge.Service;
        var stats = service.Stats;
        var shm = service.SharedMemory;

        var tick = shm?.TickCount;
        var moving = tick is not null && _previousTick is not null && tick != _previousTick;
        _previousTick = tick;

        _watch.Update(_state.Status.State == SupervisorState.Running, shm, stats.MqttMessagesTotal);

        var entries = _bridge.Radio.Entries;
        var radio = entries.Skip(Math.Max(0, entries.Count - RadioEntryLimit)).Reverse().ToArray();

        return new DiagnosticsReading(
            _bridge.IsStarted,
            _bridge.IsStarted ? _bridge.Broker.Port : 0,
            _bridge.StartError,
            stats,
            service.Current.Session,
            shm,
            moving,
            _watch.NoTelemetryWarning && _bridge.IsStarted,
            radio,
            _store.Problem);
    }

    private void RaiseChanged()
    {
        var handlers = Changed;
        if (handlers is null) return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // One broken subscriber must not starve the others.
            }
        }
    }
}
