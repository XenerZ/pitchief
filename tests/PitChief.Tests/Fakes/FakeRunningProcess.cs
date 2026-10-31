using System.Collections.Concurrent;
using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Fakes;

/// <summary>Scriptable process: it "exits" when waited on for at least <see cref="ExitsAfter"/>.</summary>
public sealed class FakeRunningProcess : IRunningProcess
{
    public int Id { get; init; } = 1234;

    public DateTimeOffset StartedAt { get; init; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public bool HasExited { get; set; }

    /// <summary>Reported as WindowHealth.Unresponsive while the process is alive.</summary>
    public bool Unresponsive { get; set; }

    /// <summary>Reported as WindowHealth.FatalDialog while the process is alive.</summary>
    public bool FatalDialog { get; set; }

    /// <summary>How long the process needs to exit after a stop request; <c>null</c> means it never exits on its own.</summary>
    public TimeSpan? ExitsAfter { get; set; }

    /// <summary>When set, <see cref="Kill"/> throws it (e.g. access denied) and the process keeps running.</summary>
    public Exception? KillException { get; set; }

    public int KillCount { get; private set; }

    public List<TimeSpan> WaitTimeouts { get; } = [];

    /// <summary>Returned by <see cref="HideWindows"/>; by default the main window was hidden, so hiding ends at once.</summary>
    public WindowHideResult HideWindowsResult { get; set; } = new(AnyHidden: true, MainWindowHidden: true);

    /// <summary>When set, <see cref="HideWindows"/> throws it.</summary>
    public Exception? HideWindowsException { get; set; }

    /// <summary>Runs at the start of every <see cref="HideWindows"/> call; lets a test hold a call in progress.</summary>
    public Action? BeforeHideWindows { get; set; }

    /// <summary>Calls to <see cref="HideWindows"/>, which the supervisor makes from a background task.</summary>
    public int HideWindowsCount => Volatile.Read(ref _hideWindowsCount);

    public int ShowWindowsCount { get; private set; }

    /// <summary>"Hide" (when a <see cref="HideWindows"/> call returns) and "Show", in order.</summary>
    public ConcurrentQueue<string> WindowCalls { get; } = new();

    private int _hideWindowsCount;

    /// <summary>Runs inside every <see cref="CheckWindows"/> call; lets a test model a slow probe (e.g. advance the clock).</summary>
    public Action? OnCheckWindows { get; set; }

    public WindowHealth CheckWindows()
    {
        OnCheckWindows?.Invoke();
        return HasExited ? default : new WindowHealth(FatalDialog, Unresponsive);
    }

    public WindowHideResult HideWindows()
    {
        Interlocked.Increment(ref _hideWindowsCount);
        BeforeHideWindows?.Invoke();
        WindowCalls.Enqueue("Hide");
        if (HideWindowsException is not null) throw HideWindowsException;
        return HideWindowsResult;
    }

    public void ShowWindows()
    {
        ShowWindowsCount++;
        WindowCalls.Enqueue("Show");
    }

    public Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken ct)
    {
        WaitTimeouts.Add(timeout);
        if (!HasExited && ExitsAfter is { } after && after <= timeout) HasExited = true;
        return Task.FromResult(HasExited);
    }

    public void Kill()
    {
        KillCount++;
        if (KillException is not null) throw KillException;
        HasExited = true;
    }
}
