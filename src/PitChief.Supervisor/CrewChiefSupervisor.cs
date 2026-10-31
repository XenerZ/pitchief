using System.Collections.Concurrent;
using PitChief.Core;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;
using PitChief.Supervisor.Watchdog;

namespace PitChief.Supervisor;

/// <summary>
/// State machine that owns the CrewChief process: adopts or detects an existing instance, runs the pre-launch
/// steps, launches, stops, and restarts CrewChief when <see cref="WatchdogPolicy"/> says so.
/// </summary>
/// <remarks>
/// Start/stop/restart/take-over (and the watchdog's own restart) are serialised by one
/// <see cref="SemaphoreSlim"/>. Status transitions are queued while the lock is held and
/// <see cref="StatusChanged"/> is raised only after it is released, in transition order. An interrupted
/// start/restart never leaves the transient Starting/Restarting status behind (see <c>RelaunchAsync</c>).
/// Disposing stops supervision but leaves CrewChief running; the next <see cref="InitializeAsync"/> adopts it.
/// After every launch (and on adoption) a background task hides CrewChief's windows, splash first, until its main
/// window is hidden (CrewChief's own minimize settings do not hide it, M0/E4). It never takes the lock and ends on
/// success, after 60 s, or on stop, show, a new launch or dispose.
/// </remarks>
public sealed class CrewChiefSupervisor : ICrewChiefSupervisor, IAsyncDisposable
{
    public const string ForeignRunningMessage =
        "CrewChief is running outside PitChief. Use TakeOverAsync to take control.";

    public const string ForeignStopFailedMessage =
        "Could not stop the CrewChief instance running outside PitChief.";

    private const int LogTailLines = 20;

    private const string StartFailedPrefix = "Start failed";

    private const string RestartFailedPrefix = "Restart failed";

    /// <summary>
    /// After a launch (or adoption) CrewChief's UI thread may not process window messages for 8-15 s while it starts,
    /// so an unresponsive window only counts as a hang once this much time has passed. The fatal start-up dialog
    /// and the tick stall are not subject to it.
    /// </summary>
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan WatchdogInterval = TimeSpan.FromSeconds(1);

    /// <summary>A longer gap between samples means the system slept; timers measured across it are meaningless.</summary>
    private static readonly TimeSpan MaxSampleGap = TimeSpan.FromSeconds(5);

    /// <summary>How far the saved launch time may be from the process start time for the process to count as ours.</summary>
    private static readonly TimeSpan AdoptionTolerance = TimeSpan.FromSeconds(2);

    /// <summary>Extra wait after <see cref="CrewChiefLauncher.StopAsync"/>, so a killed process is gone before we look again.</summary>
    private static readonly TimeSpan ExitConfirmTimeout = TimeSpan.FromSeconds(5);

    /// <summary>How often the window-hiding task looks for CrewChief's window after a launch.</summary>
    private static readonly TimeSpan WindowHidePollInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>How long after a launch the window-hiding task keeps looking (the main window came up to ~20 s late in M0).</summary>
    private static readonly TimeSpan WindowHideTimeout = TimeSpan.FromSeconds(60);

    private readonly CrewChiefLauncher _launcher;
    private readonly IProcessHost _processHost;
    private readonly CrewChiefInstall _install;
    private readonly WatchdogPolicy _policy;
    private readonly IReadOnlyList<IPreLaunchStep> _preLaunchSteps;
    private readonly IHeartbeatSource _heartbeat;
    private readonly AppSettingsStore _settings;
    private readonly IClock _clock;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentQueue<SupervisorStatus> _pendingEvents = new();
    private int _publishing;

    // Everything below is guarded by _gate (except _status reads, which are lock-free snapshots).
    private SupervisorStatus _status = new(SupervisorState.Stopped, null, null, []);
    private IRunningProcess? _process;
    private DateTimeOffset? _lastSampleAt;
    private DateTimeOffset _launchedAt; // launch or adoption time of _process, on _clock
    private long? _lastHeartbeatTick; // heartbeat TickCount at the previous watchdog sample; null = none yet
    private CancellationTokenSource? _loopCts;
    private Task _loopTask = Task.CompletedTask;
    private CancellationTokenSource? _windowHidingCts;
    private Task _windowHidingTask = Task.CompletedTask;
    private volatile bool _disposed;

    public CrewChiefSupervisor(
        CrewChiefLauncher launcher,
        IProcessHost processHost,
        CrewChiefInstall install,
        WatchdogPolicy policy,
        IEnumerable<IPreLaunchStep> preLaunchSteps,
        IHeartbeatSource heartbeat,
        AppSettingsStore settings,
        IClock clock)
    {
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _processHost = processHost ?? throw new ArgumentNullException(nameof(processHost));
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        ArgumentNullException.ThrowIfNull(preLaunchSteps);
        _preLaunchSteps = preLaunchSteps.OrderBy(step => step.Order).ToArray(); // stable for equal Order
        _heartbeat = heartbeat ?? throw new ArgumentNullException(nameof(heartbeat));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public SupervisorStatus Status => Volatile.Read(ref _status);

    public event Action<SupervisorStatus>? StatusChanged;

    /// <summary>False in tests, which drive the watchdog through <see cref="RunWatchdogOnceAsync"/> instead of the 1 s timer.</summary>
    internal bool BackgroundLoopEnabled { get; init; } = true;

    /// <summary>The wait between window-hiding attempts; tests replace <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</summary>
    internal Func<TimeSpan, CancellationToken, Task> WindowHideDelay { get; init; } = Task.Delay;

    /// <summary>The window-hiding task of the latest launch; it never faults. Tests await it.</summary>
    internal Task WindowHidingTask => Volatile.Read(ref _windowHidingTask);

    public Task InitializeAsync(CancellationToken ct) => RunExclusiveAsync(_ => InitializeCore(), ct);

    public Task StartAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunExclusiveAsync(token => StartCoreAsync(request, token), ct);
    }

    public Task StopAsync(CancellationToken ct) => RunExclusiveAsync(StopCoreAsync, ct);

    public Task RestartAsync(CancellationToken ct) => RunExclusiveAsync(RestartCoreAsync, ct);

    public Task TakeOverAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunExclusiveAsync(token => TakeOverCoreAsync(request, token), ct);
    }

    public Task ShowCrewChiefWindowAsync() => RunExclusiveAsync(_ => ShowWindowCore(), CancellationToken.None);

    /// <summary>
    /// One watchdog tick: samples CrewChief's health and acts on the <see cref="WatchdogPolicy"/> verdict.
    /// The background loop calls this every second; tests call it directly.
    /// </summary>
    internal async Task RunWatchdogOnceAsync(CancellationToken ct = default)
    {
        // A start/stop/restart in progress decides what there is to watch; skip this tick rather than wait.
        if (!_gate.Wait(0)) return;

        SupervisorStatus? restarting = null;
        try
        {
            var current = _status;
            if (current.State is not (SupervisorState.Running or SupervisorState.Hung)
                || _process is not { } process
                || current.Request is not { } request)
            {
                return;
            }

            var now = _clock.UtcNow;
            if (_lastSampleAt is { } last && now - last > MaxSampleGap)
            {
                // The system slept: the hang/stall timers span the sleep, so they start afresh. The restart history
                // stays, so a sleep can never defeat the restart cap.
                _lastSampleAt = now;
                _lastHeartbeatTick = null;
                _policy.ResetTimers();
                return;
            }

            var alive = !process.HasExited;
            // CheckWindows probes windows and can block for ~2 s; keep it off any caller's synchronization context.
            var health = alive ? await Task.Run(() => process.CheckWindows(), ct).ConfigureAwait(false) : default;
            // The gap is measured from the end of this sample, so a slow probe never looks like a system sleep.
            _lastSampleAt = _clock.UtcNow;
            var tick = _heartbeat.TickCount;
            var tickExpected = _heartbeat.TickExpected;
            // The heartbeat proves the engine alive only while it is expected and rose since the previous sample.
            var engineTicking = tickExpected && tick is { } latestTick && _lastHeartbeatTick is { } previousTick
                && latestTick > previousTick;
            _lastHeartbeatTick = tick;
            // The fatal dialog is a hang at once, whatever the heartbeat says. A merely unresponsive window is a hang
            // only after the startup grace and only while the heartbeat is NOT advancing (R28): in a live Assetto
            // Corsa test CrewChief's UI stopped responding for >10 s while a session loaded, yet its shared-memory
            // tickCount kept rising every 200 ms, and restarting it killed a working engineer at the start of the
            // race. A UI stall with a frozen or absent heartbeat is still a hang; WatchdogPolicy's tick-stall rule is
            // unchanged.
            var hung = health.FatalDialog
                || (health.Unresponsive && now - _launchedAt >= StartupGrace && !engineTicking);
            var sample = new HealthSample(
                At: now,
                ProcessAlive: alive,
                ExitRequested: false, // our own stops never run while the watchdog samples (same lock)
                WindowHung: hung,
                TickCount: tick,
                TickExpected: tickExpected);

            var decision = _policy.Evaluate(sample);
            switch (decision.Verdict)
            {
                case WatchdogVerdict.Healthy:
                    SetStatus(hung ? SupervisorState.Hung : SupervisorState.Running, request, null);
                    break;

                case WatchdogVerdict.Restart:
                    SetStatus(SupervisorState.Restarting, request, decision.Reason);
                    restarting = _status;
                    break;

                case WatchdogVerdict.GiveUp:
                    await StopProcessAsync(process, ct).ConfigureAwait(false);
                    _process = null;
                    SetStatus(
                        SupervisorState.Error,
                        request,
                        decision.Reason,
                        LogTail.FromNewestFile(_install.Paths.DebugLogsFolder, LogTailLines));
                    break;
            }
        }
        finally
        {
            _gate.Release();
            PublishPendingEvents();
        }

        // Second phase under a fresh lock, so "Restarting" reaches listeners before the (up to 10 s) stop.
        if (restarting is not null)
            await CompleteRestartAsync(restarting, ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;

        Task loop;
        Task windowHiding;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            StopLoop();
            StopWindowHiding();
            loop = _loopTask;
            windowHiding = _windowHidingTask;
        }
        finally
        {
            _gate.Release();
        }

        await loop.ConfigureAwait(false);
        await windowHiding.ConfigureAwait(false); // never faults
        PublishPendingEvents();
    }

    private async Task RunExclusiveAsync(Func<CancellationToken, Task> operation, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await operation(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            PublishPendingEvents();
        }
    }

    private Task InitializeCore()
    {
        if (_process is not null || _status.State != SupervisorState.Stopped) return Task.CompletedTask;

        var running = _processHost.FindRunning(_install.Paths.ExePath);
        if (running is not { HasExited: false }) return Task.CompletedTask;

        if (TryGetAdoptableRequest(running, _settings.Load()) is { } request)
        {
            _process = running;
            _policy.Reset();
            _lastSampleAt = _clock.UtcNow;
            _launchedAt = _lastSampleAt.Value; // adoption time: how long it already ran is unknown
            _lastHeartbeatTick = null;
            SetStatus(SupervisorState.Running, request, null);
            // It was hidden before PitChief went away; keep it so. An already hidden main window never counts as
            // "hidden by this loop", so the loop just polls for the full 60 s and hides it if it reappears (R21).
            StartWindowHiding(running);
        }
        else
        {
            SetStatus(SupervisorState.ForeignRunning, null, ForeignRunningMessage);
        }

        return Task.CompletedTask;
    }

    /// <summary>The process is ours when its PID and start time match what we saved at our last launch.</summary>
    private static LaunchRequest? TryGetAdoptableRequest(IRunningProcess process, AppSettings saved)
    {
        if (saved.LastLaunchedPid != process.Id
            || saved.LastLaunchedAt is not { } launchedAt
            || (launchedAt - process.StartedAt).Duration() > AdoptionTolerance
            || string.IsNullOrWhiteSpace(saved.LastGameId)
            || string.IsNullOrWhiteSpace(saved.LastProfile))
        {
            return null;
        }

        return new LaunchRequest(saved.LastGameId, saved.LastProfile);
    }

    private async Task StartCoreAsync(LaunchRequest request, CancellationToken ct)
    {
        var current = _status;
        if (current.State is (SupervisorState.Starting or SupervisorState.Running or SupervisorState.Hung
                or SupervisorState.Restarting)
            && current.Request == request)
        {
            return;
        }

        if (BlockedByForeignInstance()) return;

        // A live _process here is ours, running with another request; it is stopped first.
        var previousRequest = current.Request;
        SetStatus(SupervisorState.Starting, request, null);
        _policy.Reset();
        if (await RelaunchAsync(request, previousRequest, StartFailedPrefix, ct).ConfigureAwait(false))
            SetStatus(SupervisorState.Running, request, null);
    }

    private async Task StopCoreAsync(CancellationToken ct)
    {
        // A foreign instance is only ever stopped through TakeOverAsync.
        if (_status.State == SupervisorState.ForeignRunning) return;

        if (_process is { } process) await StopProcessAsync(process, ct).ConfigureAwait(false);
        _process = null;
        _policy.Reset();
        SetStatus(SupervisorState.Stopped, null, null);
    }

    private async Task RestartCoreAsync(CancellationToken ct)
    {
        if (_status.State == SupervisorState.ForeignRunning || _status.Request is not { } request) return;
        if (BlockedByForeignInstance()) return;

        SetStatus(SupervisorState.Restarting, request, null);
        _policy.Reset(); // a user-requested restart forgives the watchdog's history
        if (await RelaunchAsync(request, request, RestartFailedPrefix, ct).ConfigureAwait(false))
            SetStatus(SupervisorState.Running, request, null);
    }

    private async Task TakeOverCoreAsync(LaunchRequest request, CancellationToken ct)
    {
        if (_process is not { HasExited: false }
            && _processHost.FindRunning(_install.Paths.ExePath) is { HasExited: false } foreign)
        {
            await StopProcessAsync(foreign, ct).ConfigureAwait(false);
            if (!foreign.HasExited)
            {
                SetStatus(SupervisorState.ForeignRunning, null, ForeignStopFailedMessage);
                return;
            }
        }

        await StartCoreAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>Second phase of a watchdog restart; does nothing if another operation changed the status meanwhile.</summary>
    private async Task CompleteRestartAsync(SupervisorStatus restarting, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_status, restarting)) return;

            var request = restarting.Request!;
            // Ours died (it was not hung): CrewChief may have restarted itself, e.g. after a setting was saved in its
            // own window. Never launch a second instance; we cannot know the new one's profile, so it is not adopted.
            if (BlockedByForeignInstance()) return;

            // The process may already be dead; stopping it is then a no-op.
            if (await RelaunchAsync(request, request, RestartFailedPrefix, ct).ConfigureAwait(false))
            {
                _policy.RecordRestart(_clock.UtcNow);
                SetStatus(SupervisorState.Running, request, null);
            }
        }
        finally
        {
            _gate.Release();
            PublishPendingEvents();
        }
    }

    /// <summary>
    /// Stops the process we track (if any), then launches <paramref name="request"/>. Never leaves the transient
    /// Starting/Restarting status behind: on cancellation it falls back to the still-running previous process
    /// (Running with <paramref name="previousRequest"/>) or to Stopped; on any other exception it reports Error with
    /// the log tail. Both then rethrow. Returns false when <see cref="LaunchAsync"/> already reported an Error.
    /// </summary>
    private async Task<bool> RelaunchAsync(
        LaunchRequest request, LaunchRequest? previousRequest, string failurePrefix, CancellationToken ct)
    {
        try
        {
            if (_process is { } previous)
            {
                await StopProcessAsync(previous, ct).ConfigureAwait(false);
                _process = null;
            }

            return await LaunchAsync(request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (_process is { HasExited: false } && previousRequest is not null)
            {
                // The stop was interrupted: the old CrewChief still runs, so keep supervising it.
                _lastSampleAt = _clock.UtcNow;
                SetStatus(SupervisorState.Running, previousRequest, null);
            }
            else
            {
                _process = null;
                SetStatus(SupervisorState.Stopped, null, null);
            }

            throw;
        }
        catch (Exception ex)
        {
            // _process stays tracked if it is still alive, so a later Start/Stop can stop it again.
            SetStatus(
                SupervisorState.Error,
                request,
                $"{failurePrefix}: {ex.Message}",
                LogTail.FromNewestFile(_install.Paths.DebugLogsFolder, LogTailLines));
            throw;
        }
    }

    /// <summary>
    /// Runs the pre-launch steps and starts CrewChief. On success the process is tracked and the launch saved;
    /// on failure the status is <see cref="SupervisorState.Error"/>. The caller sets the success status.
    /// </summary>
    private async Task<bool> LaunchAsync(LaunchRequest request, CancellationToken ct)
    {
        foreach (var step in _preLaunchSteps)
        {
            try
            {
                await step.RunAsync(request, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // RelaunchAsync turns this into Stopped
            }
            catch (Exception ex)
            {
                SetStatus(SupervisorState.Error, request, $"Pre-launch step failed: {ex.Message}");
                return false;
            }
        }

        IRunningProcess process;
        try
        {
            process = _launcher.Launch(request.GameId, request.ProfileName);
        }
        catch (Exception ex)
        {
            SetStatus(SupervisorState.Error, request, $"Could not start CrewChief: {ex.Message}");
            return false;
        }

        _process = process;
        _lastSampleAt = _clock.UtcNow;
        _launchedAt = _lastSampleAt.Value;
        _lastHeartbeatTick = null; // a new process counts afresh
        SaveLaunch(process, request);
        StartWindowHiding(process);
        return true;
    }

    /// <summary>
    /// Starts (lock held) the background task that hides <paramref name="process"/>'s windows, replacing the previous
    /// one. The task itself never takes the lock, so neither the caller nor other operations wait for it.
    /// </summary>
    private void StartWindowHiding(IRunningProcess process)
    {
        StopWindowHiding();
        if (_disposed) return;

        var cts = new CancellationTokenSource();
        var token = cts.Token; // read before the task runs: StopWindowHiding may dispose cts first
        _windowHidingCts = cts;
        Volatile.Write(ref _windowHidingTask, Task.Run(() => HideWindowsAsync(process, token)));
    }

    /// <summary>
    /// Cancels the window-hiding task (lock held); only <see cref="DisposeAsync"/> and <see cref="ShowWindowCore"/>
    /// wait for it. The cancelled source is disposed at once: the task only reads
    /// <see cref="CancellationToken.IsCancellationRequested"/> and passes the (already cancelled) token on, which
    /// stays safe after disposal.
    /// </summary>
    private void StopWindowHiding()
    {
        if (_windowHidingCts is not { } cts) return;

        cts.Cancel();
        cts.Dispose();
        _windowHidingCts = null;
    }

    /// <summary>
    /// Every 250 ms for up to 60 s, hides whatever CrewChief window is visible, until its main window is hidden.
    /// CrewChief first shows a splash screen and replaces it with the main window up to ~20 s after start (M0), so
    /// hiding the splash alone does not end the loop. Never throws: a failed hide only leaves the window visible.
    /// </summary>
    private async Task HideWindowsAsync(IRunningProcess process, CancellationToken ct)
    {
        var attempts = 1 + (int)(WindowHideTimeout / WindowHidePollInterval);
        try
        {
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0) await WindowHideDelay(WindowHidePollInterval, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || process.HasExited || process.HideWindows().MainWindowHidden) return;
            }
        }
        catch (Exception)
        {
            // Cancelled (stop, show, new launch, dispose) or the window probe failed; Task 10 adds logging.
        }
    }

    private async Task ShowWindowCore()
    {
        // Showing is the user's choice: stop hiding and wait out a HideWindows call in progress (it never takes the
        // lock and never faults), so the window cannot disappear again right after it is shown.
        var hiding = _windowHidingTask;
        StopWindowHiding();
        await hiding.ConfigureAwait(false);
        if (_process is { HasExited: false } process) process.ShowWindows();
    }

    private void SaveLaunch(IRunningProcess process, LaunchRequest request)
    {
        try
        {
            _settings.Save(_settings.Load() with
            {
                LastLaunchedPid = process.Id,
                LastLaunchedAt = process.StartedAt,
                LastGameId = request.GameId,
                LastProfile = request.ProfileName,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // CrewChief is running; only adoption after a PitChief restart is lost, so do not fail the launch.
        }
    }

    /// <summary>
    /// When we do not own a live process but a CrewChief is running, reports <see cref="SupervisorState.ForeignRunning"/>
    /// so a second instance is never launched.
    /// </summary>
    private bool BlockedByForeignInstance()
    {
        if (_process is { HasExited: false }) return false;
        if (_processHost.FindRunning(_install.Paths.ExePath) is not { HasExited: false }) return false;

        _process = null;
        SetStatus(SupervisorState.ForeignRunning, null, ForeignRunningMessage);
        return true;
    }

    /// <summary><c>-c_exit</c>, kill after 5 s, then make sure the process is really gone before anyone looks again.</summary>
    private async Task StopProcessAsync(IRunningProcess process, CancellationToken ct)
    {
        if (ReferenceEquals(process, _process)) StopWindowHiding();
        await _launcher.StopAsync(process, ct).ConfigureAwait(false);
        if (!process.HasExited)
            await process.WaitForExitAsync(ExitConfirmTimeout, ct).ConfigureAwait(false);
    }

    /// <summary>Records a transition (lock held). Unchanged statuses raise nothing.</summary>
    private void SetStatus(
        SupervisorState state, LaunchRequest? request, string? message, IReadOnlyList<string>? logTail = null)
    {
        var next = new SupervisorStatus(state, request, message, logTail ?? []);
        if (next.SameAs(_status)) return;

        Volatile.Write(ref _status, next);
        _pendingEvents.Enqueue(next);

        switch (state)
        {
            case SupervisorState.Running or SupervisorState.Hung:
                StartLoop();
                break;
            case SupervisorState.Stopped or SupervisorState.Error or SupervisorState.ForeignRunning:
                StopLoop();
                break;
        }
    }

    /// <summary>
    /// Raises queued <see cref="StatusChanged"/> events; never called with the lock held. One publisher at a time
    /// keeps events in order, and a handler that calls back into the supervisor cannot deadlock. Each handler is
    /// isolated: one that throws affects neither the other handlers nor the operation or watchdog that published.
    /// </summary>
    private void PublishPendingEvents()
    {
        while (!_pendingEvents.IsEmpty && Interlocked.CompareExchange(ref _publishing, 1, 0) == 0)
        {
            try
            {
                while (_pendingEvents.TryDequeue(out var status))
                {
                    if (StatusChanged is not { } handlers) continue;

                    foreach (var handler in handlers.GetInvocationList().Cast<Action<SupervisorStatus>>())
                    {
                        try
                        {
                            handler(status);
                        }
                        catch (Exception)
                        {
                            // Swallowed until Task 10 adds logging: a broken subscriber must not break supervision.
                        }
                    }
                }
            }
            finally
            {
                Volatile.Write(ref _publishing, 0);
            }
        }
    }

    private void StartLoop()
    {
        if (!BackgroundLoopEnabled || _disposed || _loopCts is not null) return;

        var cts = new CancellationTokenSource();
        _loopCts = cts;
        _loopTask = Task.Run(() => RunLoopAsync(cts.Token));
    }

    private void StopLoop()
    {
        // Cancel only: the loop may be waiting for the lock we hold, so it is awaited only in DisposeAsync.
        _loopCts?.Cancel();
        _loopCts = null;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(WatchdogInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await RunWatchdogOnceAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // One failing tick (e.g. a failed restart, already reported as Error) must not end the loop.
                    // Task 10 adds logging; until then the next tick simply tries again.
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopped.
        }
    }
}
