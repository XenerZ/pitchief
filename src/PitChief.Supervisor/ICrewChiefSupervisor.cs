using PitChief.Core;

namespace PitChief.Supervisor;

/// <summary>Starts, stops and watches CrewChief; the only component that controls the CrewChief process.</summary>
public interface ICrewChiefSupervisor
{
    SupervisorStatus Status { get; }

    /// <summary>Raised once per real status change, never while an operation holds the supervisor's lock.</summary>
    event Action<SupervisorStatus>? StatusChanged;

    /// <summary>Adopts a CrewChief instance PitChief launched earlier, or reports a foreign one.</summary>
    Task InitializeAsync(CancellationToken ct);

    Task StartAsync(LaunchRequest request, CancellationToken ct);

    Task StopAsync(CancellationToken ct);

    Task RestartAsync(CancellationToken ct);

    /// <summary>Stops a CrewChief instance running outside PitChief and starts ours.</summary>
    Task TakeOverAsync(LaunchRequest request, CancellationToken ct);
}
