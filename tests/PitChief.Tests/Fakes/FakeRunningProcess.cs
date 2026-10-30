using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Fakes;

/// <summary>Scriptable process: it "exits" when waited on for at least <see cref="ExitsAfter"/>.</summary>
public sealed class FakeRunningProcess : IRunningProcess
{
    public int Id { get; init; } = 1234;

    public DateTimeOffset StartedAt { get; init; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public bool HasExited { get; set; }

    public bool Hung { get; set; }

    /// <summary>How long the process needs to exit after a stop request; <c>null</c> means it never exits on its own.</summary>
    public TimeSpan? ExitsAfter { get; set; }

    /// <summary>When set, <see cref="Kill"/> throws it (e.g. access denied) and the process keeps running.</summary>
    public Exception? KillException { get; set; }

    public int KillCount { get; private set; }

    public List<TimeSpan> WaitTimeouts { get; } = [];

    /// <summary>Returned by <see cref="HideWindows"/>: whether a visible window was found and hidden.</summary>
    public bool HideWindowsResult { get; set; } = true;

    /// <summary>When set, <see cref="HideWindows"/> throws it.</summary>
    public Exception? HideWindowsException { get; set; }

    /// <summary>Calls to <see cref="HideWindows"/>, which the supervisor makes from a background task.</summary>
    public int HideWindowsCount => Volatile.Read(ref _hideWindowsCount);

    public int ShowWindowsCount { get; private set; }

    private int _hideWindowsCount;

    public bool IsHung() => !HasExited && Hung;

    public bool HideWindows()
    {
        Interlocked.Increment(ref _hideWindowsCount);
        if (HideWindowsException is not null) throw HideWindowsException;
        return HideWindowsResult;
    }

    public void ShowWindows() => ShowWindowsCount++;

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
