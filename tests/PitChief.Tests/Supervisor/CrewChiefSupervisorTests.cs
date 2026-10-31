using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;
using PitChief.Supervisor.Watchdog;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Supervisor;

public sealed class CrewChiefSupervisorTests : IDisposable
{
    private const string AccArguments = "-game ACC -profile \"Wyścig liga\" -skip_updates";

    private static readonly LaunchRequest Acc = new("ACC", "Wyścig liga");
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private readonly FakeClock _clock = new();
    private readonly FakeProcessHost _host = new();
    private readonly FakeHeartbeatSource _heartbeat = new();
    private readonly WatchdogPolicy _policy = new();
    private readonly CrewChiefInstall _install;
    private readonly AppSettingsStore _settings;

    public CrewChiefSupervisorTests()
    {
        Directory.CreateDirectory(_root);
        var installFolder = Path.Combine(_root, "CrewChief");
        _install = new CrewChiefInstall(
            installFolder, new Version(4, 0), new CrewChiefPaths(installFolder, Path.Combine(_root, "Documents")));
        _settings = new AppSettingsStore(Path.Combine(_root, "pitchief.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private CrewChiefSupervisor CreateSupervisor(params IPreLaunchStep[] steps)
        => CreateSupervisor((_, _) => Task.CompletedTask, steps);

    /// <param name="hideDelay">Replaces the 250 ms wait between window-hiding attempts.</param>
    private CrewChiefSupervisor CreateSupervisor(
        Func<TimeSpan, CancellationToken, Task> hideDelay, params IPreLaunchStep[] steps)
        => new(new CrewChiefLauncher(_host, _install), _host, _install, _policy, steps, _heartbeat, _settings, _clock)
        {
            BackgroundLoopEnabled = false,
            WindowHideDelay = hideDelay,
        };

    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private static readonly WindowHideResult NothingHidden = new(AnyHidden: false, MainWindowHidden: false);
    private static readonly WindowHideResult SplashHidden = new(AnyHidden: true, MainWindowHidden: false);
    private static readonly WindowHideResult MainHidden = new(AnyHidden: true, MainWindowHidden: true);

    /// <summary>
    /// A hide delay that only ends when the loop is cancelled; <c>Waiting</c> completes once the loop is parked in it
    /// (i.e. after its first attempt).
    /// </summary>
    private static (Func<TimeSpan, CancellationToken, Task> Delay, Task Waiting) NeverEndingDelay()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return ((_, ct) =>
        {
            waiting.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }, waiting.Task);
    }

    private static List<SupervisorStatus> Record(CrewChiefSupervisor supervisor)
    {
        var events = new List<SupervisorStatus>();
        supervisor.StatusChanged += events.Add;
        return events;
    }

    private static SupervisorState[] States(IEnumerable<SupervisorStatus> events) => events.Select(e => e.State).ToArray();

    /// <summary>One watchdog tick, one second after the previous one.</summary>
    private async Task TickAsync(CrewChiefSupervisor supervisor)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        await supervisor.RunWatchdogOnceAsync();
    }

    private async Task TickAsync(CrewChiefSupervisor supervisor, int seconds)
    {
        for (var i = 0; i < seconds; i++) await TickAsync(supervisor);
    }

    private List<FakeRunningProcess> QueueProcesses(int count)
    {
        var processes = Enumerable.Range(1, count)
            .Select(i => new FakeRunningProcess { Id = 100 + i, ExitsAfter = TimeSpan.FromSeconds(1) })
            .ToList();
        foreach (var process in processes) _host.StartQueue.Enqueue(process);
        return processes;
    }

    private sealed class FakeStep(int order, Func<LaunchRequest, Task> run) : IPreLaunchStep
    {
        public int Order => order;

        public Task RunAsync(LaunchRequest request, CancellationToken ct) => run(request);
    }

    [Fact]
    public async Task Initialize_adopts_process_we_launched()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
        var running = new FakeRunningProcess { Id = 4321, StartedAt = startedAt };
        _host.Running = running;
        _settings.Save(new AppSettings
        {
            LastLaunchedPid = 4321,
            LastLaunchedAt = startedAt.AddMilliseconds(1500),
            LastGameId = "ACC",
            LastProfile = "Wyścig liga",
        });
        var supervisor = CreateSupervisor();

        await supervisor.InitializeAsync(Ct);

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Acc, supervisor.Status.Request);
        Assert.Empty(_host.Started);

        // The adopted process is supervised like one we started: a crash restarts it with the same request.
        running.HasExited = true;
        await TickAsync(supervisor);
        Assert.Equal(AccArguments, Assert.Single(_host.Started).Arguments);
    }

    [Fact]
    public async Task Initialize_reports_foreign_instance()
    {
        _host.Running = new FakeRunningProcess { Id = 999 };
        var supervisor = CreateSupervisor();

        await supervisor.InitializeAsync(Ct);

        Assert.Equal(SupervisorState.ForeignRunning, supervisor.Status.State);
        Assert.Null(supervisor.Status.Request);
        Assert.Equal(CrewChiefSupervisor.ForeignRunningMessage, supervisor.Status.Message);
        Assert.Contains("TakeOverAsync", supervisor.Status.Message);
        Assert.Empty(_host.Started);
    }

    [Fact]
    public async Task Initialize_treats_reused_pid_with_other_start_time_as_foreign()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
        _host.Running = new FakeRunningProcess { Id = 4321, StartedAt = startedAt };
        _settings.Save(new AppSettings
        {
            LastLaunchedPid = 4321,
            LastLaunchedAt = startedAt.AddSeconds(3),
            LastGameId = "ACC",
            LastProfile = "Wyścig liga",
        });
        var supervisor = CreateSupervisor();

        await supervisor.InitializeAsync(Ct);

        Assert.Equal(SupervisorState.ForeignRunning, supervisor.Status.State);
    }

    [Fact]
    public async Task Initialize_without_running_instance_stays_stopped_without_event()
    {
        var supervisor = CreateSupervisor();
        var events = Record(supervisor);

        await supervisor.InitializeAsync(Ct);

        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
        Assert.Empty(events);
    }

    [Fact]
    public async Task Start_while_foreign_running_does_not_launch_second_instance()
    {
        _host.Running = new FakeRunningProcess { Id = 999 };
        var supervisor = CreateSupervisor();
        await supervisor.InitializeAsync(Ct);

        await supervisor.StartAsync(Acc, Ct);

        Assert.Empty(_host.Started);
        Assert.Empty(_host.RunToExitCalls);
        Assert.Equal(SupervisorState.ForeignRunning, supervisor.Status.State);
        Assert.Contains("TakeOverAsync", supervisor.Status.Message);
    }

    [Fact]
    public async Task Start_detects_foreign_instance_started_after_initialize()
    {
        var supervisor = CreateSupervisor();
        await supervisor.InitializeAsync(Ct);
        _host.Running = new FakeRunningProcess { Id = 999 };

        await supervisor.StartAsync(Acc, Ct);

        Assert.Empty(_host.Started);
        Assert.Equal(SupervisorState.ForeignRunning, supervisor.Status.State);
    }

    [Fact]
    public async Task TakeOver_stops_foreign_and_starts_ours()
    {
        var foreign = new FakeRunningProcess { Id = 999, ExitsAfter = TimeSpan.FromSeconds(1) };
        _host.Running = foreign;
        _host.NextStarted = new FakeRunningProcess { Id = 555 };
        var supervisor = CreateSupervisor();
        await supervisor.InitializeAsync(Ct);

        await supervisor.TakeOverAsync(Acc, Ct);

        Assert.Equal("-c_exit", Assert.Single(_host.RunToExitCalls).Arguments);
        Assert.True(foreign.HasExited);
        Assert.Equal(AccArguments, Assert.Single(_host.Started).Arguments);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Acc, supervisor.Status.Request);
        Assert.Equal(555, _settings.Load().LastLaunchedPid);
    }

    [Fact]
    public async Task Start_runs_pre_launch_steps_in_order_before_launch()
    {
        var log = new List<string>();
        Func<LaunchRequest, Task> Run(int order) => request =>
        {
            log.Add($"{order}:{request.ProfileName}:{_host.Started.Count}");
            return Task.CompletedTask;
        };
        var supervisor = CreateSupervisor(new FakeStep(2, Run(2)), new FakeStep(0, Run(0)), new FakeStep(1, Run(1)));

        await supervisor.StartAsync(Acc, Ct);

        // Every step ran, in Order, before the process was started.
        Assert.Equal(["0:Wyścig liga:0", "1:Wyścig liga:0", "2:Wyścig liga:0"], log);
        Assert.Equal(AccArguments, Assert.Single(_host.Started).Arguments);
        Assert.Equal(_install.Paths.ExePath, _host.Started[0].ExePath);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Acc, supervisor.Status.Request);
    }

    [Fact]
    public async Task Start_saves_launch_details_and_keeps_other_settings()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 9, 30, 0, TimeSpan.Zero);
        _host.NextStarted = new FakeRunningProcess { Id = 777, StartedAt = startedAt };
        _settings.Save(new AppSettings { Language = "en" });
        var supervisor = CreateSupervisor();

        await supervisor.StartAsync(Acc, Ct);

        var saved = _settings.Load();
        Assert.Equal(777, saved.LastLaunchedPid);
        Assert.Equal(startedAt, saved.LastLaunchedAt);
        Assert.Equal("ACC", saved.LastGameId);
        Assert.Equal("Wyścig liga", saved.LastProfile);
        Assert.Equal("en", saved.Language);
    }

    [Fact]
    public async Task Start_with_same_request_while_running_is_a_no_op()
    {
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        await supervisor.StartAsync(Acc, Ct);

        Assert.Single(_host.Started);
        Assert.Empty(events);
    }

    [Fact]
    public async Task Failing_pre_launch_step_sets_error_and_does_not_launch()
    {
        var laterStepRan = false;
        var supervisor = CreateSupervisor(
            new FakeStep(0, _ => throw new InvalidOperationException("profile is locked")),
            new FakeStep(1, _ =>
            {
                laterStepRan = true;
                return Task.CompletedTask;
            }));

        await supervisor.StartAsync(Acc, Ct);

        Assert.Equal(SupervisorState.Error, supervisor.Status.State);
        Assert.Equal("Pre-launch step failed: profile is locked", supervisor.Status.Message);
        Assert.Equal(Acc, supervisor.Status.Request);
        Assert.False(laterStepRan);
        Assert.Empty(_host.Started);
        Assert.Null(_settings.Load().LastLaunchedPid);
    }

    [Fact]
    public async Task Crash_triggers_restart_with_same_request()
    {
        var processes = QueueProcesses(2);
        var stepRuns = 0;
        var supervisor = CreateSupervisor(new FakeStep(0, _ =>
        {
            stepRuns++;
            return Task.CompletedTask;
        }));
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        processes[0].HasExited = true;
        await TickAsync(supervisor);

        Assert.Equal([SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.All(events, e => Assert.Equal(Acc, e.Request));
        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(_host.Started[0], _host.Started[1]);
        Assert.Equal(2, stepRuns);
        Assert.Empty(_host.RunToExitCalls); // the crashed process needs no -c_exit
        Assert.Equal(processes[1].Id, _settings.Load().LastLaunchedPid);

        // The new process is healthy: nothing else happens.
        await TickAsync(supervisor);
        Assert.Equal(2, events.Count);
        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task Crash_while_another_CrewChief_runs_reports_foreign_instead_of_launching_a_second()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        // CrewChief restarted itself (e.g. after a setting was saved in its own window): ours died, a new one runs.
        processes[0].HasExited = true;
        _host.Running = new FakeRunningProcess { Id = 777 };
        await TickAsync(supervisor);

        Assert.Single(_host.Started);
        Assert.Equal([SupervisorState.Restarting, SupervisorState.ForeignRunning], States(events));
        Assert.Equal(CrewChiefSupervisor.ForeignRunningMessage, supervisor.Status.Message);
        Assert.Null(supervisor.Status.Request);

        // The watchdog has stopped: nothing else happens.
        await TickAsync(supervisor);
        Assert.Single(_host.Started);
        Assert.Equal(SupervisorState.ForeignRunning, supervisor.Status.State);
    }

    [Fact]
    public async Task Hung_window_for_10_seconds_triggers_restart()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        await TickAsync(supervisor, 45); // the startup grace (45 s) passes with a responsive window
        processes[0].Unresponsive = true;
        for (var i = 0; i < 10; i++) await TickAsync(supervisor); // hung for 0..9 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickAsync(supervisor); // hung for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal("-c_exit", Assert.Single(_host.RunToExitCalls).Arguments);
        Assert.True(processes[0].HasExited);
        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task GiveUp_sets_error_with_log_tail()
    {
        var logs = _install.Paths.DebugLogsFolder;
        Directory.CreateDirectory(logs);
        var older = Path.Combine(logs, "console_2025_12_31-10-00-00.txt");
        File.WriteAllLines(older, ["old 1", "old 2"]);
        File.SetLastWriteTimeUtc(older, new DateTime(2025, 12, 31, 10, 0, 0, DateTimeKind.Utc));
        var newest = Path.Combine(logs, "console_2026_01_01-00-00-00.txt");
        File.WriteAllLines(newest, Enumerable.Range(1, 30).Select(i => $"line {i}"));
        File.SetLastWriteTimeUtc(newest, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var processes = QueueProcesses(4);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        for (var i = 0; i < WatchdogPolicy.MaxRestarts; i++)
        {
            processes[i].HasExited = true;
            await TickAsync(supervisor);
            Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        }

        processes[3].HasExited = true;
        await TickAsync(supervisor);

        var status = supervisor.Status;
        Assert.Equal(SupervisorState.Error, status.State);
        Assert.StartsWith("too many restarts", status.Message);
        Assert.Equal(Acc, status.Request);
        Assert.Equal(Enumerable.Range(11, 20).Select(i => $"line {i}"), status.LogTail);
        Assert.Equal(4, _host.Started.Count);

        // The watchdog has stopped: further ticks change nothing.
        await TickAsync(supervisor);
        Assert.Equal(4, _host.Started.Count);
        Assert.Same(status, supervisor.Status);
    }

    [Fact]
    public async Task Gap_over_5_seconds_skips_tick_and_keeps_restart_history()
    {
        var processes = QueueProcesses(5);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        for (var i = 0; i < WatchdogPolicy.MaxRestarts; i++)
        {
            processes[i].HasExited = true;
            await TickAsync(supervisor);
        }

        // System sleep: the next sample comes 6 s after the last one.
        processes[3].HasExited = true;
        _clock.Advance(TimeSpan.FromSeconds(5));
        await TickAsync(supervisor);

        Assert.Equal(4, _host.Started.Count); // tick skipped
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);

        await TickAsync(supervisor);

        // The sleep does not forgive the three restarts: this crash gives up.
        Assert.Equal(4, _host.Started.Count);
        Assert.Equal(SupervisorState.Error, supervisor.Status.State);
        Assert.StartsWith("too many restarts", supervisor.Status.Message);
    }

    [Fact]
    public async Task Gap_over_5_seconds_restarts_the_hang_timer()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await TickAsync(supervisor, 45); // past the startup grace
        processes[0].Unresponsive = true;
        await TickAsync(supervisor, 5); // hung for 0..4 s

        _clock.Advance(TimeSpan.FromSeconds(5));
        await TickAsync(supervisor); // gap: skipped, timers reset
        await TickAsync(supervisor, 9); // hung for 0..8 s after the gap

        Assert.Single(_host.Started);
        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
    }

    [Fact]
    public async Task Slow_window_probe_is_not_a_sleep_gap_and_keeps_restart_history()
    {
        var processes = QueueProcesses(5);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        for (var i = 0; i < WatchdogPolicy.MaxRestarts; i++)
        {
            processes[i].HasExited = true;
            await TickAsync(supervisor);
        }

        // A WinForms CrewChief with several unresponsive windows: each probe takes ~6 s.
        processes[3].OnCheckWindows = () => _clock.Advance(TimeSpan.FromSeconds(6));
        await TickAsync(supervisor, 3);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);

        processes[3].HasExited = true;
        await TickAsync(supervisor);

        Assert.Equal(4, _host.Started.Count);
        Assert.Equal(SupervisorState.Error, supervisor.Status.State);
        Assert.StartsWith("too many restarts", supervisor.Status.Message);
    }

    [Fact]
    public async Task Watchdog_skips_tick_while_an_operation_holds_the_lock()
    {
        var processes = QueueProcesses(1);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.RunToExitGate = gate.Task;

        var stop = supervisor.StopAsync(Ct); // holds the lock while waiting for -c_exit
        Assert.False(stop.IsCompleted);
        processes[0].HasExited = true;
        _heartbeat.Reads = 0;
        await TickAsync(supervisor);

        Assert.Equal(0, _heartbeat.Reads); // no sample was taken
        Assert.Single(_host.Started); // no restart of the process being stopped

        gate.SetResult();
        await stop;
        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
        Assert.Single(_host.Started);
    }

    [Fact]
    public async Task Stop_asks_CrewChief_to_exit_and_reports_stopped()
    {
        var processes = QueueProcesses(1);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);

        await supervisor.StopAsync(Ct);

        Assert.Equal("-c_exit", Assert.Single(_host.RunToExitCalls).Arguments);
        Assert.True(processes[0].HasExited);
        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
        Assert.Null(supervisor.Status.Request);

        // A stopped CrewChief is not restarted by the watchdog.
        await TickAsync(supervisor);
        Assert.Single(_host.Started);
    }

    [Fact]
    public async Task Restart_stops_and_relaunches_same_request()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        await supervisor.RestartAsync(Ct);

        Assert.Equal("-c_exit", Assert.Single(_host.RunToExitCalls).Arguments);
        Assert.True(processes[0].HasExited);
        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(_host.Started[0], _host.Started[1]);
        Assert.Equal([SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(Acc, supervisor.Status.Request);
    }

    [Fact]
    public async Task Unresponsive_window_during_the_startup_grace_is_not_a_hang()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        processes[0].Unresponsive = true;
        await TickAsync(supervisor, 44); // 1..44 s after launch

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Empty(events);
        Assert.Single(_host.Started);
        Assert.Empty(_host.RunToExitCalls);
    }

    [Fact]
    public async Task Window_unresponsive_for_10_seconds_after_the_grace_triggers_restart()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        processes[0].Unresponsive = true;
        await TickAsync(supervisor, 54); // grace over at 45 s; hung for 0..9 s at 45..54 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickAsync(supervisor); // 55 s: hung for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task Fatal_startup_dialog_is_a_hang_from_the_first_second_without_grace()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        var events = Record(supervisor);

        processes[0].FatalDialog = true;
        await TickAsync(supervisor, 10); // dialog seen at 1 s; hung for 0..9 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickAsync(supervisor); // 11 s: hung for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(2, _host.Started.Count);
        Assert.True(processes[0].HasExited);
    }

    /// <summary>Watchdog ticks, one second apart, with the heartbeat advancing by 5 before each one (R28).</summary>
    private async Task TickWithHeartbeatAsync(CrewChiefSupervisor supervisor, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _heartbeat.TickCount = (_heartbeat.TickCount ?? 0) + 5;
            await TickAsync(supervisor);
        }
    }

    [Fact]
    public async Task Unresponsive_window_while_the_heartbeat_advances_is_not_a_hang()
    {
        // Live AC test (R28): CrewChief's UI froze for >10 s while a session loaded, but its engine kept ticking.
        var processes = QueueProcesses(2);
        _heartbeat.TickExpected = true;
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await TickWithHeartbeatAsync(supervisor, 45); // past the startup grace
        var events = Record(supervisor);

        processes[0].Unresponsive = true;
        await TickWithHeartbeatAsync(supervisor, 30);

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Empty(events); // never Hung
        Assert.Single(_host.Started);
        Assert.Empty(_host.RunToExitCalls);
    }

    [Fact]
    public async Task Unresponsive_window_with_a_frozen_heartbeat_triggers_restart_after_10_seconds()
    {
        var processes = QueueProcesses(2);
        _heartbeat.TickExpected = true;
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await TickWithHeartbeatAsync(supervisor, 45); // past the startup grace, engine ticking
        var events = Record(supervisor);

        processes[0].Unresponsive = true; // and from now on TickCount stays where it is
        await TickAsync(supervisor, 10); // hung for 0..9 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickAsync(supervisor); // hung (and stalled) for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(2, _host.Started.Count);
        Assert.True(processes[0].HasExited);
    }

    [Fact]
    public async Task Unresponsive_window_without_an_expected_heartbeat_triggers_restart_after_10_seconds()
    {
        // No game / shared memory disabled: TickExpected is false, so a changing TickCount proves nothing.
        var processes = QueueProcesses(2);
        _heartbeat.TickExpected = false;
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await TickWithHeartbeatAsync(supervisor, 45);
        var events = Record(supervisor);

        processes[0].Unresponsive = true;
        await TickWithHeartbeatAsync(supervisor, 10); // hung for 0..9 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickWithHeartbeatAsync(supervisor, 1); // hung for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task Fatal_dialog_while_the_heartbeat_advances_triggers_restart_after_10_seconds()
    {
        var processes = QueueProcesses(2);
        _heartbeat.TickExpected = true;
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await TickWithHeartbeatAsync(supervisor, 45);
        var events = Record(supervisor);

        processes[0].FatalDialog = true;
        processes[0].Unresponsive = true;
        await TickWithHeartbeatAsync(supervisor, 10); // hung for 0..9 s

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Single(_host.Started);

        await TickWithHeartbeatAsync(supervisor, 1); // hung for 10 s

        Assert.Equal([SupervisorState.Hung, SupervisorState.Restarting, SupervisorState.Running], States(events));
        Assert.Equal(2, _host.Started.Count);
        Assert.True(processes[0].HasExited);
    }

    [Fact]
    public async Task Relaunched_process_gets_a_fresh_startup_grace()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);

        processes[0].Unresponsive = true;
        await TickAsync(supervisor, 55); // watchdog restart at 55 s
        Assert.Equal(2, _host.Started.Count);

        processes[1].Unresponsive = true;
        await TickAsync(supervisor, 44); // 1..44 s after the relaunch

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(2, _host.Started.Count);

        await TickAsync(supervisor); // 45 s after the relaunch: grace over, hang starts

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
        Assert.Equal(2, _host.Started.Count);
    }

    [Fact]
    public async Task Adopted_process_gets_its_startup_grace_from_the_adoption_time()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
        var running = new FakeRunningProcess { Id = 4321, StartedAt = startedAt };
        _host.Running = running;
        _settings.Save(new AppSettings
        {
            LastLaunchedPid = 4321,
            LastLaunchedAt = startedAt.AddMilliseconds(1500),
            LastGameId = "ACC",
            LastProfile = "Wyścig liga",
        });
        _clock.Advance(TimeSpan.FromHours(1)); // long after the process' own start time
        var supervisor = CreateSupervisor();
        await supervisor.InitializeAsync(Ct);

        running.Unresponsive = true;
        await TickAsync(supervisor, 44);

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);

        await TickAsync(supervisor); // 45 s after adoption

        Assert.Equal(SupervisorState.Hung, supervisor.Status.State);
    }

    [Fact]
    public async Task Status_changes_are_raised_once_per_transition()
    {
        var process = new FakeRunningProcess { ExitsAfter = TimeSpan.FromSeconds(1) };
        _host.NextStarted = process;
        var supervisor = CreateSupervisor();
        var events = Record(supervisor);

        await supervisor.InitializeAsync(Ct);
        await supervisor.StartAsync(Acc, Ct);
        await supervisor.StartAsync(Acc, Ct);
        await TickAsync(supervisor, 45);
        process.Unresponsive = true;
        await TickAsync(supervisor);
        await TickAsync(supervisor);
        process.Unresponsive = false;
        await TickAsync(supervisor);
        await TickAsync(supervisor);
        await supervisor.StopAsync(Ct);
        await supervisor.StopAsync(Ct);

        Assert.Equal(
            [
                SupervisorState.Starting,
                SupervisorState.Running,
                SupervisorState.Hung,
                SupervisorState.Running,
                SupervisorState.Stopped,
            ],
            States(events));
        Assert.Same(events[^1], supervisor.Status);
        Assert.Single(_host.Started);
    }

    [Fact]
    public async Task Background_loop_restarts_crashed_process()
    {
        var processes = QueueProcesses(2);
        await using var supervisor = new CrewChiefSupervisor(
            new CrewChiefLauncher(_host, _install), _host, _install, _policy, [], _heartbeat, _settings, _clock);
        var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sawRestarting = false;
        supervisor.StatusChanged += status =>
        {
            if (status.State == SupervisorState.Restarting) sawRestarting = true;
            else if (sawRestarting && status.State == SupervisorState.Running) restarted.TrySetResult();
        };
        await supervisor.StartAsync(Acc, Ct);

        processes[0].HasExited = true;
        await restarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(2, _host.Started.Count);
    }

    private static readonly LaunchRequest Ams2 = new("AMS2", "Liga");

    private IEnumerable<string> WriteDebugLog(int lines)
    {
        Directory.CreateDirectory(_install.Paths.DebugLogsFolder);
        var all = Enumerable.Range(1, lines).Select(i => $"line {i}").ToList();
        File.WriteAllLines(Path.Combine(_install.Paths.DebugLogsFolder, "console.txt"), all);
        return all.TakeLast(20);
    }

    [Fact]
    public async Task Cancelled_start_with_other_request_keeps_supervising_old_process()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        _host.RunToExitGate = new TaskCompletionSource().Task; // -c_exit never returns
        using var cts = new CancellationTokenSource();

        var start = supervisor.StartAsync(Ams2, cts.Token);
        Assert.Equal(SupervisorState.Starting, supervisor.Status.State);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Acc, supervisor.Status.Request);
        Assert.False(processes[0].HasExited);
        Assert.Single(_host.Started);

        // Not stuck: the next start with the new request goes through.
        _host.RunToExitGate = Task.CompletedTask;
        await supervisor.StartAsync(Ams2, Ct);

        Assert.True(processes[0].HasExited);
        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Ams2, supervisor.Status.Request);
    }

    [Fact]
    public async Task Cancelled_start_after_old_process_stopped_goes_to_stopped()
    {
        QueueProcesses(2);
        using var cts = new CancellationTokenSource();
        var cancelInStep = false;
        var supervisor = CreateSupervisor(new FakeStep(0, _ =>
        {
            if (cancelInStep)
            {
                cts.Cancel();
                cts.Token.ThrowIfCancellationRequested();
            }

            return Task.CompletedTask;
        }));
        await supervisor.StartAsync(Acc, Ct);
        cancelInStep = true;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => supervisor.StartAsync(Ams2, cts.Token));

        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
        Assert.Null(supervisor.Status.Request);
        Assert.Single(_host.Started);

        cancelInStep = false;
        await supervisor.StartAsync(Ams2, Ct);

        Assert.Equal(2, _host.Started.Count);
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(Ams2, supervisor.Status.Request);
    }

    [Fact]
    public async Task Kill_failure_during_restart_sets_error_with_log_tail()
    {
        var expectedTail = WriteDebugLog(30);
        var processes = QueueProcesses(1);
        processes[0].ExitsAfter = null; // ignores -c_exit, so Kill is needed
        processes[0].KillException = new InvalidOperationException("Access is denied.");
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => supervisor.RestartAsync(Ct));

        var status = supervisor.Status;
        Assert.Equal(SupervisorState.Error, status.State);
        Assert.Equal("Restart failed: Access is denied.", status.Message);
        Assert.Equal(Acc, status.Request);
        Assert.Equal(expectedTail, status.LogTail);
        Assert.Single(_host.Started);

        // Not stuck: the still-running process is tracked and can be stopped once Kill works again.
        processes[0].KillException = null;
        await supervisor.StopAsync(Ct);
        Assert.True(processes[0].HasExited);
        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
    }

    [Fact]
    public async Task Throwing_status_handler_does_not_break_watchdog_restart()
    {
        var processes = QueueProcesses(2);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        supervisor.StatusChanged += _ => throw new InvalidOperationException("broken subscriber");
        var events = Record(supervisor);

        processes[0].HasExited = true;
        await TickAsync(supervisor);

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(2, _host.Started.Count);
        Assert.Equal([SupervisorState.Restarting, SupervisorState.Running], States(events));
    }

    [Fact]
    public async Task Start_hides_CrewChief_windows_after_launch()
    {
        var process = QueueProcesses(1)[0];
        var supervisor = CreateSupervisor();

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(1, process.HideWindowsCount);
    }

    [Fact]
    public async Task Window_hiding_retries_every_250_ms_until_a_window_was_hidden()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = NothingHidden;
        var delays = new List<TimeSpan>();
        var supervisor = CreateSupervisor((delay, _) =>
        {
            delays.Add(delay);
            if (delays.Count == 3) process.HideWindowsResult = MainHidden; // the window appears
            return Task.CompletedTask;
        });

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(4, process.HideWindowsCount);
        Assert.Equal([TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250)], delays);
    }

    [Fact]
    public async Task Window_hiding_keeps_going_after_the_splash_until_the_main_window_is_hidden()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden; // only the splash screen is up
        var delays = 0;
        var supervisor = CreateSupervisor((_, _) =>
        {
            if (++delays == 5) process.HideWindowsResult = MainHidden; // the main window replaces the splash
            return Task.CompletedTask;
        });

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(6, process.HideWindowsCount);
    }

    [Fact]
    public async Task Window_hiding_waits_for_an_invisible_main_window_to_become_visible_and_hides_it()
    {
        var process = QueueProcesses(1)[0];
        // Splash hidden, then the titled main window exists but is still invisible (WinForms Load): nothing to hide,
        // and an invisible main window does not count (R21).
        var results = new Queue<WindowHideResult>([SplashHidden, NothingHidden, NothingHidden, NothingHidden]);
        process.HideWindowsResult = results.Dequeue();
        var supervisor = CreateSupervisor((_, _) =>
        {
            // The main window becomes visible once the queue is drained; this call hides it.
            process.HideWindowsResult = results.Count > 0 ? results.Dequeue() : MainHidden;
            return Task.CompletedTask;
        });

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(5, process.HideWindowsCount);
    }

    [Fact]
    public async Task Window_hiding_gives_up_after_60_seconds()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden;
        var delays = new List<TimeSpan>();
        var supervisor = CreateSupervisor((delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(TimeSpan.FromSeconds(60), delays.Aggregate(TimeSpan.Zero, (sum, d) => sum + d));
        Assert.Equal(241, process.HideWindowsCount); // at 0 ms, 250 ms, ..., 60 s
        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
    }

    [Fact]
    public async Task Window_hiding_neither_blocks_start_nor_holds_the_operation_lock()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden;
        var (delay, waiting) = NeverEndingDelay();
        var supervisor = CreateSupervisor(delay);

        await supervisor.StartAsync(Acc, Ct).WaitAsync(TestTimeout);
        await waiting.WaitAsync(TestTimeout);
        Assert.False(supervisor.WindowHidingTask.IsCompleted);

        // Another operation gets the lock while the hiding loop waits; stopping CrewChief also ends the loop.
        await supervisor.StopAsync(Ct).WaitAsync(TestTimeout);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
        Assert.Equal(1, process.HideWindowsCount);
    }

    [Fact]
    public async Task Window_hiding_ignores_exceptions()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsException = new InvalidOperationException("window went away");
        var supervisor = CreateSupervisor();

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout); // does not throw

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
    }

    [Fact]
    public async Task Dispose_stops_window_hiding()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden;
        var (delay, waiting) = NeverEndingDelay();
        var supervisor = CreateSupervisor(delay);
        await supervisor.StartAsync(Acc, Ct);
        await waiting.WaitAsync(TestTimeout);
        var hiding = supervisor.WindowHidingTask;

        await supervisor.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        Assert.True(hiding.IsCompletedSuccessfully);
        Assert.Equal(1, process.HideWindowsCount);
    }

    [Fact]
    public async Task Restart_and_watchdog_restart_hide_the_new_process_windows()
    {
        var processes = QueueProcesses(3);
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);

        await supervisor.RestartAsync(Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);
        Assert.Equal(1, processes[1].HideWindowsCount);

        processes[1].HasExited = true;
        await TickAsync(supervisor);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);
        Assert.Equal(3, _host.Started.Count);
        Assert.Equal(1, processes[2].HideWindowsCount);
    }

    [Fact]
    public async Task TakeOver_hides_our_new_process_windows()
    {
        _host.Running = new FakeRunningProcess { Id = 999, ExitsAfter = TimeSpan.FromSeconds(1) };
        var ours = new FakeRunningProcess { Id = 555 };
        _host.NextStarted = ours;
        var supervisor = CreateSupervisor();
        await supervisor.InitializeAsync(Ct);

        await supervisor.TakeOverAsync(Acc, Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(1, ours.HideWindowsCount);
    }

    [Fact]
    public async Task ShowCrewChiefWindow_shows_tracked_process_and_stops_hiding_it()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden;
        var (delay, waiting) = NeverEndingDelay();
        var supervisor = CreateSupervisor(delay);
        await supervisor.StartAsync(Acc, Ct);
        await waiting.WaitAsync(TestTimeout);

        await supervisor.ShowCrewChiefWindowAsync();

        Assert.Equal(1, process.ShowWindowsCount);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout); // must not hide it again
        Assert.Equal(1, process.HideWindowsCount);
    }

    [Fact]
    public async Task ShowCrewChiefWindow_waits_for_an_in_flight_hide_before_showing()
    {
        var process = QueueProcesses(1)[0];
        process.HideWindowsResult = SplashHidden;
        var hideEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseHide = new ManualResetEventSlim();
        process.BeforeHideWindows = () =>
        {
            hideEntered.TrySetResult();
            releaseHide.Wait(TestTimeout);
        };
        var supervisor = CreateSupervisor();
        await supervisor.StartAsync(Acc, Ct);
        await hideEntered.Task.WaitAsync(TestTimeout); // a HideWindows call is in progress

        var show = supervisor.ShowCrewChiefWindowAsync();
        Assert.False(show.IsCompleted);
        Assert.Equal(0, process.ShowWindowsCount);

        releaseHide.Set();
        await show.WaitAsync(TestTimeout);

        Assert.Equal(["Hide", "Show"], process.WindowCalls.ToArray()); // shown after the hide, not hidden again
        Assert.True(supervisor.WindowHidingTask.IsCompleted);
    }

    [Fact]
    public async Task Initialize_keeps_an_adopted_process_hidden_polling_until_timeout()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
        // Its main window is already hidden, so there is nothing to hide and the loop never sees "main hidden" (R21).
        var running = new FakeRunningProcess { Id = 4321, StartedAt = startedAt, HideWindowsResult = NothingHidden };
        _host.Running = running;
        _settings.Save(new AppSettings
        {
            LastLaunchedPid = 4321,
            LastLaunchedAt = startedAt,
            LastGameId = "ACC",
            LastProfile = "Wyścig liga",
        });
        var delays = new List<TimeSpan>();
        var supervisor = CreateSupervisor((delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });

        await supervisor.InitializeAsync(Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(SupervisorState.Running, supervisor.Status.State);
        Assert.Equal(241, running.HideWindowsCount); // at 0 ms, 250 ms, ..., 60 s
        Assert.Equal(TimeSpan.FromSeconds(60), delays.Aggregate(TimeSpan.Zero, (sum, d) => sum + d));
    }

    [Fact]
    public async Task Initialize_hides_an_adopted_main_window_that_becomes_visible()
    {
        var startedAt = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);
        var running = new FakeRunningProcess { Id = 4321, StartedAt = startedAt, HideWindowsResult = NothingHidden };
        _host.Running = running;
        _settings.Save(new AppSettings
        {
            LastLaunchedPid = 4321,
            LastLaunchedAt = startedAt,
            LastGameId = "ACC",
            LastProfile = "Wyścig liga",
        });
        var delays = 0;
        var supervisor = CreateSupervisor((_, _) =>
        {
            if (++delays == 10) running.HideWindowsResult = MainHidden; // e.g. restored from the tray
            return Task.CompletedTask;
        });

        await supervisor.InitializeAsync(Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(11, running.HideWindowsCount);
    }

    [Fact]
    public async Task Initialize_does_not_hide_a_foreign_instance()
    {
        var foreign = new FakeRunningProcess { Id = 999 };
        _host.Running = foreign;
        var supervisor = CreateSupervisor();

        await supervisor.InitializeAsync(Ct);
        await supervisor.WindowHidingTask.WaitAsync(TestTimeout);

        Assert.Equal(0, foreign.HideWindowsCount);
    }

    [Fact]
    public async Task ShowCrewChiefWindow_without_tracked_process_is_a_no_op()
    {
        var processes = QueueProcesses(1);
        var supervisor = CreateSupervisor();

        await supervisor.ShowCrewChiefWindowAsync(); // never started

        await supervisor.StartAsync(Acc, Ct);
        await supervisor.StopAsync(Ct);
        await supervisor.ShowCrewChiefWindowAsync(); // stopped

        Assert.Equal(0, processes[0].ShowWindowsCount);
        Assert.Equal(SupervisorState.Stopped, supervisor.Status.State);
    }
}
