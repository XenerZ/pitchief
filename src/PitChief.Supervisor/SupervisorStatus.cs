using PitChief.Core;

namespace PitChief.Supervisor;

public enum SupervisorState
{
    Stopped,
    Starting,
    Running,
    Hung,
    Restarting,
    Error,
    ForeignRunning,
}

/// <summary>Snapshot of what the supervisor is doing.</summary>
/// <param name="State">Current state.</param>
/// <param name="Request">The request CrewChief runs (or ran, for <see cref="SupervisorState.Error"/>) with; null when stopped or foreign.</param>
/// <param name="Message">English explanation for <see cref="SupervisorState.Error"/>, <see cref="SupervisorState.Restarting"/> and <see cref="SupervisorState.ForeignRunning"/>.</param>
/// <param name="LogTail">Last lines of the newest CrewChief debug log when the watchdog gave up; otherwise empty.</param>
public sealed record SupervisorStatus(
    SupervisorState State,
    LaunchRequest? Request,
    string? Message,
    IReadOnlyList<string> LogTail)
{
    /// <summary>Value equality including the contents of <see cref="LogTail"/> (record equality compares the list by reference).</summary>
    internal bool SameAs(SupervisorStatus other)
        => State == other.State
            && Request == other.Request
            && Message == other.Message
            && LogTail.SequenceEqual(other.LogTail);
}
