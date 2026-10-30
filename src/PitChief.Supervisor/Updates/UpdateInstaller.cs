using PitChief.Core;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;

namespace PitChief.Supervisor.Updates;

/// <summary>
/// Downloads a CrewChief MSI and installs it with msiexec. CrewChief is stopped first and restarted afterwards only if
/// it was running; the MSI picks its own install folder from the registry, so no path is passed to it.
/// </summary>
/// <param name="http">Client used to download the MSI.</param>
/// <param name="host">Runs msiexec.</param>
/// <param name="supervisor">Stops CrewChief before the install and restarts it afterwards.</param>
/// <param name="readExeVersion">Reads the version of an exe; defaults to <see cref="WindowsInstallSources.ReadExeVersion"/>.</param>
/// <param name="logsFolder">Where the msiexec log goes; defaults to <see cref="AppPaths.LogsFolder"/>.</param>
/// <param name="downloadFolder">Where the MSI is downloaded; defaults to <c>%TEMP%\PitChief</c>.</param>
public sealed class UpdateInstaller(
    HttpClient http,
    IProcessHost host,
    ICrewChiefSupervisor supervisor,
    Func<string, Version?>? readExeVersion = null,
    string? logsFolder = null,
    string? downloadFolder = null)
{
    private const int RestartRequiredExitCode = 3010;
    private static readonly TimeSpan MsiTimeout = TimeSpan.FromMinutes(10);

    private readonly Func<string, Version?> _readExeVersion = readExeVersion ?? WindowsInstallSources.ReadExeVersion;
    private readonly string _logsFolder = logsFolder ?? AppPaths.LogsFolder;
    private readonly string _downloadFolder = downloadFolder ?? Path.Combine(Path.GetTempPath(), "PitChief");

    public async Task<UpdateResult> InstallAsync(
        UpdateInfo info, CrewChiefInstall install, IProgress<double>? progress, CancellationToken ct)
    {
        var before = supervisor.Status;

        // StopAsync does not touch a CrewChief PitChief did not start, so msiexec would run against a locked exe.
        if (before.State == SupervisorState.ForeignRunning)
        {
            return new UpdateResult(
                UpdateOutcome.Failed, null,
                "CrewChief is running outside PitChief. Take over or close it before updating.");
        }

        var restartRequest = before.State is SupervisorState.Running or SupervisorState.Hung ? before.Request : null;

        try
        {
            await supervisor.StopAsync(ct);

            if (host.FindRunning(install.Paths.ExePath) is { HasExited: false })
            {
                return new UpdateResult(
                    UpdateOutcome.Failed, null, "CrewChief is still running; the update was not installed.");
            }

            return await DownloadAndInstallAsync(info, install, progress, ct);
        }
        finally
        {
            // The old version still exists after a failed install, so restart on every path, cancellation included.
            if (restartRequest is not null)
                await supervisor.StartAsync(restartRequest, CancellationToken.None);
        }
    }

    private async Task<UpdateResult> DownloadAndInstallAsync(
        UpdateInfo info, CrewChiefInstall install, IProgress<double>? progress, CancellationToken ct)
    {
        var version = info.Version.ToString();
        var msiPath = Path.Combine(_downloadFolder, $"CrewChiefV4-{version}.msi");
        var logPath = Path.Combine(_logsFolder, $"msi-{version}.log");

        try
        {
            Directory.CreateDirectory(_downloadFolder);
            Directory.CreateDirectory(_logsFolder);
            await DownloadAsync(info.MsiUrl, msiPath, progress, ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return new UpdateResult(UpdateOutcome.Failed, null, $"MSI download failed: {e.Message}");
        }

        var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
        var arguments = $"/i \"{msiPath}\" /passive /norestart /l*v \"{logPath}\"";
        var exitCode = await host.RunToExitAsync(msiexec, arguments, MsiTimeout, ct);

        if (exitCode is not (0 or RestartRequiredExitCode))
            return new UpdateResult(UpdateOutcome.Failed, logPath, $"msiexec exit code {exitCode}");

        if (_readExeVersion(install.Paths.ExePath) != info.Version)
            return new UpdateResult(UpdateOutcome.Failed, logPath, "Installed version did not change");

        return new UpdateResult(
            UpdateOutcome.Installed,
            logPath,
            exitCode == RestartRequiredExitCode ? "Windows restart required to finish the update." : null);
    }

    private async Task DownloadAsync(Uri url, string path, IProgress<double>? progress, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(ct);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total is > 0) progress?.Report(Math.Min(1.0, (double)done / total.Value));
            }
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover partial download is overwritten by the next attempt.
        }
    }
}
