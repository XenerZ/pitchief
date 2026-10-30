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

    public bool IsHung() => !HasExited && Hung;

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
