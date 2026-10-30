using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Fakes;

/// <summary>In-memory <see cref="IProcessHost"/> that records every call and never starts a real process.</summary>
public sealed class FakeProcessHost : IProcessHost
{
    public FakeRunningProcess NextStarted { get; set; } = new();

    public IRunningProcess? Running { get; set; }

    public List<(string ExePath, string Arguments)> Started { get; } = [];

    public List<(string ExePath, string Arguments, TimeSpan Timeout)> RunToExitCalls { get; } = [];

    /// <summary>Invoked for every <see cref="RunToExitAsync"/> call; returns the exit code or throws.</summary>
    public Func<string, int> OnRunToExit { get; set; } = _ => 0;

    public IRunningProcess Start(string exePath, string arguments)
    {
        Started.Add((exePath, arguments));
        return NextStarted;
    }

    public IRunningProcess? FindRunning(string exePath) => Running;

    public Task<int> RunToExitAsync(string exePath, string arguments, TimeSpan timeout, CancellationToken ct)
    {
        RunToExitCalls.Add((exePath, arguments, timeout));
        return Task.FromResult(OnRunToExit(arguments));
    }
}
