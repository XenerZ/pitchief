using PitChief.Bridge;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.Supervisor;
using PitChief.Telemetry.Storage;

namespace PitChief.UI;

/// <summary>One poll of everything the diagnostics show.</summary>
/// <param name="BridgeRunning">The bridge loops run.</param>
/// <param name="BridgeError">Why the bridge did not start; null otherwise.</param>
/// <param name="Stats">SimHub and heartbeat counters.</param>
/// <param name="Session">Session of the latest SimHub snapshot; null before the first.</param>
/// <param name="SharedMemory">Latest shared-memory read; null while CrewChief's region is unavailable.</param>
/// <param name="HeartbeatMoving">CrewChief's <c>TickCount</c> changed since the previous poll.</param>
/// <param name="WaitingForTelemetry">CrewChief runs and SimHub answers without game data (neutral: the game may be in its menu).</param>
/// <param name="Radio">The newest radio entries, newest first (at most <see cref="DiagnosticsMonitor.RadioEntryLimit"/>).</param>
/// <param name="TelemetryStore">State of the telemetry database (shown localized; the raw detail is in the log).</param>
public sealed record DiagnosticsReading(
    bool BridgeRunning,
    string? BridgeError,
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

    public SimSourceState SimHub { get; init; } = SimSourceState.Unavailable;

    /// <summary>How often SimHub's data changes; null until known.</summary>
    public double? SimHubHz { get; init; }

    public TimeSpan? SimHubLatency { get; init; }

    /// <summary>SimHub's game code (<c>AssettoCorsa</c>, <c>LMU</c>) of the current session; null without one.</summary>
    public string? SimHubGame { get; init; }

    /// <summary>Cars in the session, the player's included.</summary>
    public int DriverCount { get; init; }

    /// <summary>AC's CrewChiefEx app (SimHub's source of AC opponents); read only while AC runs, else null.</summary>
    public bool? AcCrewChiefExActive { get; init; }

    /// <summary>SimHub's data comes slower than 30 Hz: racing lines are approximate (SimHub Free gives 10 Hz).</summary>
    public bool LowRate => SimHubHz is < 30;
}

/// <summary>
/// Polls the bridge and the supervisor once per <see cref="PollInterval"/> (after <see cref="Start"/>) and publishes
/// the result in <see cref="Current"/>. Tests call <see cref="Poll"/>
/// directly with a fake clock instead of starting the timer.
/// </summary>
/// <remarks><see cref="Changed"/> is raised on a thread-pool thread; subscribers marshal with <c>InvokeAsync</c>.</remarks>
public sealed class DiagnosticsMonitor : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    public const int RadioEntryLimit = 50;

    private readonly AppState _state;
    private readonly TelemetryBridge _bridge;
    private readonly Func<bool?> _acCrewChiefEx;
    private readonly ITelemetryStore _store;
    private readonly Lock _gate = new();
    private Timer? _timer;
    private long? _previousTick;
    private volatile DiagnosticsReading _current;
    private bool _disposed;

    /// <param name="acCrewChiefEx">Reads AC's CrewChiefEx switch (<see cref="AcCrewChiefExCheck"/> by default).</param>
    public DiagnosticsMonitor(AppState state, TelemetryBridge bridge, ITelemetryStore store, Func<bool?>? acCrewChiefEx = null)
    {
        _state = state;
        _bridge = bridge;
        _store = store;
        _acCrewChiefEx = acCrewChiefEx ?? (() => AcCrewChiefExCheck.IsActive(AcCrewChiefExCheck.DefaultPythonIni()));
        lock (_gate) _current = Read();
    }

    public event Action? Changed;

    public DiagnosticsReading Current => _current;

    /// <summary>Reads AC's CrewChiefEx switch now (onboarding; while driving it is part of <see cref="Current"/>).</summary>
    public bool? CheckAcCrewChiefEx() => _acCrewChiefEx();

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

        var race = service.Current;
        var simHub = _bridge.SimHubState;
        var game = simHub == SimSourceState.Live ? race.Info?.Game : null;

        var entries = _bridge.Radio.Entries;
        var radio = entries.Skip(Math.Max(0, entries.Count - RadioEntryLimit)).Reverse().ToArray();

        return new DiagnosticsReading(
            _bridge.IsStarted,
            _bridge.StartError,
            stats,
            race.Session,
            shm,
            moving,
            _bridge.IsStarted && _state.Status.State == SupervisorState.Running && simHub == SimSourceState.NoGame,
            radio,
            _store.Problem)
        {
            SimHub = simHub,
            SimHubHz = _bridge.SimHubHz,
            SimHubLatency = _bridge.SimHubLatency,
            SimHubGame = game,
            DriverCount = game is null ? 0 : race.Drivers.Count,
            AcCrewChiefExActive = game == "AssettoCorsa" ? _acCrewChiefEx() : null,
        };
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
