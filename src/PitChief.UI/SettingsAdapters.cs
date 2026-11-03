using PitChief.Bridge;
using PitChief.Core;
using PitChief.Settings.Apply;
using PitChief.Supervisor;
using PitChief.Supervisor.Processes;

namespace PitChief.UI;

/// <summary>The supervisor as the apply step sees it; starts go through <see cref="AppController.LaunchAsync"/> (launch steps, replay guard).</summary>
public sealed class SupervisorCrewChiefControl : ICrewChiefControl, IDisposable
{
    private readonly AppState _state;
    private readonly AppController _controller;
    private readonly IProcessHost _processes;

    public SupervisorCrewChiefControl(AppState state, AppController controller, IProcessHost processes)
    {
        _state = state;
        _controller = controller;
        _processes = processes;
        _state.Changed += OnChanged;
    }

    public event Action? Changed;

    /// <summary>
    /// Only Stopped and Running are settled. Error is busy too: a failed stop can leave a live, tracked process
    /// (the user clears it from the Start page), and so are a foreign CrewChief, a start, a restart and a hang.
    /// </summary>
    public CrewChiefRunState State => _state.Status.State switch
    {
        SupervisorState.Running => CrewChiefRunState.Running,
        SupervisorState.Stopped => CrewChiefRunState.Stopped,
        _ => CrewChiefRunState.Busy,
    };

    public LaunchRequest? Running => _state.Status.State is SupervisorState.Running ? _state.Status.Request : null;

    public string? ProfileInUse => _state.Status.State is SupervisorState.Stopped ? null : _state.Status.Request?.ProfileName;

    public bool IsProcessRunning
        => _state.Install is { } install && _processes.FindRunning(install.Paths.ExePath) is { HasExited: false };

    public Task StopAsync(CancellationToken ct) => _state.Supervisor?.StopAsync(ct) ?? Task.CompletedTask;

    public async Task StartAsync(LaunchRequest request, CancellationToken ct)
    {
        if (await _controller.LaunchAsync(request, takeOver: false, ct) is { } refused)
            throw new InvalidOperationException(refused);
    }

    public void Dispose() => _state.Changed -= OnChanged;

    private void OnChanged() => Changed?.Invoke();
}

/// <summary>Whether the player is on track, from the live race state (2 updates per second are enough).</summary>
public sealed class RaceDrivingStatus : IDrivingStatus, IDisposable
{
    private readonly IRaceStateStream _stream;
    private readonly IDisposable _subscription;

    public RaceDrivingStatus(IRaceStateStream stream)
    {
        _stream = stream;
        _subscription = stream.Subscribe(_ => Changed?.Invoke(), maxHz: 2);
    }

    public event Action? Changed;

    public bool InSession => _stream.Current.InSession;

    public bool InPit => _stream.Current.Player?.InPitLane == true;

    public DateTimeOffset? LastTelemetryAt => _stream.Current.LastTelemetryAt;

    public void Dispose() => _subscription.Dispose();
}
