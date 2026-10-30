using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Fakes;

/// <summary>In-memory <see cref="IProcessHost"/> that records every call and never starts a real process.</summary>
public sealed class FakeProcessHost : IProcessHost
{
    /// <summary>Returned by <see cref="Start"/> when <see cref="StartQueue"/> is empty.</summary>
    public FakeRunningProcess NextStarted { get; set; } = new();

    /// <summary>Processes returned by successive <see cref="Start"/> calls (one per call), before falling back to <see cref="NextStarted"/>.</summary>
    public Queue<FakeRunningProcess> StartQueue { get; } = new();

    public IRunningProcess? Running { get; set; }

    public List<(string ExePath, string Arguments)> Started { get; } = [];

    public List<(string ExePath, string Arguments, TimeSpan Timeout)> RunToExitCalls { get; } = [];

    /// <summary>Invoked for every <see cref="RunToExitAsync"/> call; returns the exit code or throws.</summary>
    public Func<string, int> OnRunToExit { get; set; } = _ => 0;

    /// <summary>Awaited by <see cref="RunToExitAsync"/> after recording the call; lets a test hold an operation mid-way.</summary>
    public Task RunToExitGate { get; set; } = Task.CompletedTask;

    public IRunningProcess Start(string exePath, string arguments)
    {
        Started.Add((exePath, arguments));
        return StartQueue.Count > 0 ? StartQueue.Dequeue() : NextStarted;
    }

    public IRunningProcess? FindRunning(string exePath) => Running;

    public async Task<int> RunToExitAsync(string exePath, string arguments, TimeSpan timeout, CancellationToken ct)
    {
        RunToExitCalls.Add((exePath, arguments, timeout));
        await RunToExitGate.WaitAsync(ct);
        return OnRunToExit(arguments);
    }
}
