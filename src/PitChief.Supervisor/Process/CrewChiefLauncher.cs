using PitChief.Supervisor.Installation;

namespace PitChief.Supervisor.Processes;

public sealed class CrewChiefLauncher(IProcessHost host, CrewChiefInstall install)
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Starts CrewChief for a game and profile.</summary>
    public IRunningProcess Launch(string gameId, string profileName)
        => host.Start(install.Paths.ExePath, CrewChiefCommandLine.Start(gameId, profileName));

    /// <summary>Asks CrewChief to exit with <c>-c_exit</c>; kills it if it is still running after 5 seconds.</summary>
    public async Task StopAsync(IRunningProcess process, CancellationToken ct)
    {
        if (process.HasExited) return;

        try
        {
            await host.RunToExitAsync(install.Paths.ExePath, CrewChiefCommandLine.Exit(), ExitTimeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failing helper must not prevent the wait-then-kill fallback below.
        }

        if (!await process.WaitForExitAsync(ExitTimeout, ct))
            process.Kill();
    }
}
