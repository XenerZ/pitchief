using PitChief.Core;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Supervisor;

public class CrewChiefLauncherTests
{
    private static readonly CrewChiefInstall Install = new(
        @"C:\CC", new Version(4, 0), new CrewChiefPaths(@"C:\CC", @"C:\Docs\CrewChiefV4"));

    private readonly FakeProcessHost _host = new();

    private CrewChiefLauncher Launcher() => new(_host, Install);

    [Fact]
    public void Launch_starts_exe_with_start_arguments()
    {
        var process = Launcher().Launch("ACC", "Wyścig liga");

        Assert.Same(_host.NextStarted, process);
        var started = Assert.Single(_host.Started);
        Assert.Equal(Install.Paths.ExePath, started.ExePath);
        Assert.Equal("-game ACC -profile \"Wyścig liga\" -skip_updates", started.Arguments);
    }

    [Fact]
    public async Task Stop_sends_c_exit_and_does_not_kill_when_process_exits_in_time()
    {
        var process = new FakeRunningProcess { ExitsAfter = TimeSpan.FromSeconds(1) };

        await Launcher().StopAsync(process, CancellationToken.None);

        var call = Assert.Single(_host.RunToExitCalls);
        Assert.Equal(Install.Paths.ExePath, call.ExePath);
        Assert.Equal("-c_exit", call.Arguments);
        Assert.Equal(TimeSpan.FromSeconds(5), call.Timeout);
        Assert.Equal(0, process.KillCount);
        Assert.True(process.HasExited);
    }

    [Fact]
    public async Task Stop_kills_after_5_seconds()
    {
        var process = new FakeRunningProcess { ExitsAfter = null };

        await Launcher().StopAsync(process, CancellationToken.None);

        Assert.Equal([TimeSpan.FromSeconds(5)], process.WaitTimeouts);
        Assert.Equal(1, process.KillCount);
    }

    [Fact]
    public async Task Stop_does_nothing_when_process_already_exited()
    {
        var process = new FakeRunningProcess { HasExited = true };

        await Launcher().StopAsync(process, CancellationToken.None);

        Assert.Empty(_host.RunToExitCalls);
        Assert.Equal(0, process.KillCount);
    }

    [Fact]
    public async Task Stop_still_waits_and_kills_when_c_exit_helper_throws()
    {
        _host.OnRunToExit = _ => throw new InvalidOperationException("cannot start helper");
        var process = new FakeRunningProcess { ExitsAfter = null };

        await Launcher().StopAsync(process, CancellationToken.None);

        Assert.Single(process.WaitTimeouts);
        Assert.Equal(1, process.KillCount);
    }

    [Fact]
    public async Task Stop_still_waits_and_kills_when_c_exit_helper_returns_non_zero()
    {
        _host.OnRunToExit = _ => -1;
        var process = new FakeRunningProcess { ExitsAfter = null };

        await Launcher().StopAsync(process, CancellationToken.None);

        Assert.Equal(1, process.KillCount);
    }
}
