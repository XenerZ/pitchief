using PitChief.Core;

namespace PitChief.Settings.Apply;

public enum CrewChiefRunState
{
    Stopped,

    /// <summary>Starting, restarting, hung, in error or a foreign instance: no restart may be started now.</summary>
    Busy,

    Running,
}

/// <summary>The part of the CrewChief supervisor the apply step needs (implemented in the UI over the supervisor).</summary>
public interface ICrewChiefControl
{
    CrewChiefRunState State { get; }

    /// <summary>The game and profile the running CrewChief uses, or null.</summary>
    LaunchRequest? Running { get; }

    /// <summary>
    /// The profile of the CrewChief PitChief supervises in any state but Stopped (starting, hung, restarting, in
    /// error): it must not be renamed, deleted or restored behind CrewChief's back.
    /// </summary>
    string? ProfileInUse { get; }

    /// <summary>A CrewChief process exists, supervised or not (started by hand, failed to stop).</summary>
    bool IsProcessRunning { get; }

    event Action? Changed;

    Task StopAsync(CancellationToken ct);

    /// <summary>Starts CrewChief through the normal launch path (with its pre-launch steps).</summary>
    Task StartAsync(LaunchRequest request, CancellationToken ct);
}

/// <summary>Whether the player is driving (implemented in the UI over the live race state).</summary>
public interface IDrivingStatus
{
    /// <summary>Telemetry arrives (a session is on).</summary>
    bool InSession { get; }

    bool InPit { get; }

    DateTimeOffset? LastTelemetryAt { get; }

    event Action? Changed;
}

public enum ApplyState
{
    /// <summary>Nothing to apply.</summary>
    Clean,

    /// <summary>Edits waiting for "Apply".</summary>
    Draft,

    /// <summary>The player is on track: asking "now or in the pits?".</summary>
    AskWhen,

    /// <summary>Waiting for the pit lane (or for CrewChief to settle).</summary>
    Pending,

    Applying,

    /// <summary>The last apply failed; the draft is kept (<see cref="ApplyCoordinator.LastError"/>).</summary>
    Error,
}
