namespace PitChief.Supervisor.Processes;

/// <summary>A running CrewChief (or helper) process, abstracted so supervision logic can be tested without real processes.</summary>
public interface IRunningProcess
{
    int Id { get; }

    DateTimeOffset StartedAt { get; }

    bool HasExited { get; }

    /// <summary>
    /// Probes the process's top-level windows (hidden ones included); can block for ~2 s per unresponsive window.
    /// Returns <c>default</c> (healthy) if the process has exited.
    /// </summary>
    WindowHealth CheckWindows();

    /// <summary>Hides every visible top-level window of the process and reports what was hidden.</summary>
    WindowHideResult HideWindows();

    /// <summary>Shows and activates the process's main window (the CrewChief one), if it has one.</summary>
    void ShowWindows();

    /// <summary>Waits up to <paramref name="timeout"/> for the process to exit; returns whether it exited.</summary>
    Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken ct);

    void Kill();
}

/// <summary>Outcome of one <see cref="IRunningProcess.CheckWindows"/> probe.</summary>
/// <param name="FatalDialog">A top-level window of the process is titled exactly "Fatal error during start up" (M0/E9).</param>
/// <param name="Unresponsive">Some top-level window of the process is not processing messages (hung or timing out).</param>
public readonly record struct WindowHealth(bool FatalDialog, bool Unresponsive);

/// <summary>Outcome of one <see cref="IRunningProcess.HideWindows"/> call.</summary>
/// <param name="AnyHidden">At least one visible window was hidden in this call.</param>
/// <param name="MainWindowHidden">
/// This call hid a visible CrewChief main window (title starting with "Crew Chief"). A splash screen does not count,
/// nor does a main window that is not visible yet (or any more), so window hiding goes on until the main window has
/// actually been seen and hidden.
/// </param>
public readonly record struct WindowHideResult(bool AnyHidden, bool MainWindowHidden);

/// <summary>Starts, finds and runs processes.</summary>
public interface IProcessHost
{
    IRunningProcess Start(string exePath, string arguments);

    /// <summary>Finds an already running process whose executable is <paramref name="exePath"/>, if any.</summary>
    IRunningProcess? FindRunning(string exePath);

    /// <summary>Runs a short-lived process to completion and returns its exit code; on timeout kills it and returns -1.</summary>
    Task<int> RunToExitAsync(string exePath, string arguments, TimeSpan timeout, CancellationToken ct);
}
