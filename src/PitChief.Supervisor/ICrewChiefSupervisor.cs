using PitChief.Core;

namespace PitChief.Supervisor;

/// <summary>Starts, stops and watches CrewChief; the only component that controls the CrewChief process.</summary>
public interface ICrewChiefSupervisor
{
    SupervisorStatus Status { get; }

    /// <summary>Raised once per real status change, never while an operation holds the supervisor's lock.</summary>
    /// <remarks>
    /// Raised on a thread-pool thread, in transition order; UI subscribers must marshal to their own thread.
    /// Exceptions thrown by a handler are swallowed and do not reach the caller or the other handlers.
    /// </remarks>
    event Action<SupervisorStatus>? StatusChanged;

    /// <summary>Adopts a CrewChief instance PitChief launched earlier, or reports a foreign one.</summary>
    Task InitializeAsync(CancellationToken ct);

    Task StartAsync(LaunchRequest request, CancellationToken ct);

    Task StopAsync(CancellationToken ct);

    Task RestartAsync(CancellationToken ct);

    /// <summary>Stops a CrewChief instance running outside PitChief and starts ours.</summary>
    Task TakeOverAsync(LaunchRequest request, CancellationToken ct);

    /// <summary>
    /// Shows CrewChief's own window, which the supervisor hides after every launch, and stops hiding it.
    /// Does nothing when no CrewChief process is tracked.
    /// </summary>
    Task ShowCrewChiefWindowAsync();
}
