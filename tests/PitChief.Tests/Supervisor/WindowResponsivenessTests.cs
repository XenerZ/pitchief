using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Supervisor;

public class WindowResponsivenessTests
{
    [Fact]
    public void Test_process_without_windows_is_not_reported_hung()
        => Assert.False(WindowResponsiveness.HasHungWindow(Environment.ProcessId));

    [Fact]
    public void Unknown_process_id_is_not_reported_hung()
        => Assert.False(WindowResponsiveness.HasHungWindow(int.MaxValue));

    [Fact]
    public async Task Windowless_process_is_not_hung_and_exited_process_is_not_hung()
    {
        var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
        var process = new WindowsProcessHost().Start(ping, "-n 30 127.0.0.1");
        try
        {
            Assert.False(process.IsHung());
        }
        finally
        {
            process.Kill();
        }

        Assert.True(await process.WaitForExitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.False(process.IsHung());
    }
}
