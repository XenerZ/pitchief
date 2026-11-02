using PitChief.Bridge;
using PitChief.Core;
using PitChief.Settings.Apply;
using PitChief.Supervisor;

namespace PitChief.UI;

/// <summary>The supervisor as the apply step sees it; starts go through <see cref="AppController.LaunchAsync"/> (launch steps, replay guard).</summary>
public sealed class SupervisorCrewChiefControl : ICrewChiefControl, IDisposable
{
    private readonly AppState _state;
    private readonly AppController _controller;

    public SupervisorCrewChiefControl(AppState state, AppController controller)
    {
        _state = state;
        _controller = controller;
        _state.Changed += OnChanged;
    }

    public event Action? Changed;

    /// <summary>
    /// Error counts as stopped (the watchdog gave up, nothing writes the profile); a foreign CrewChief, a start, a
    /// restart or a hang as busy.
    /// </summary>
    public CrewChiefRunState State => _state.Status.State switch
    {
        SupervisorState.Running => CrewChiefRunState.Running,
        SupervisorState.Stopped or SupervisorState.Error => CrewChiefRunState.Stopped,
        _ => CrewChiefRunState.Busy,
    };

    public LaunchRequest? Running => _state.Status.State is SupervisorState.Running ? _state.Status.Request : null;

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

    public bool InPit => _stream.Current.Frame?.InPitlane == true;

    public DateTimeOffset? LastTelemetryAt => _stream.Current.LastTelemetryAt;

    public void Dispose() => _subscription.Dispose();
}
