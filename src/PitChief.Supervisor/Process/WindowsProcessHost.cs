using System.ComponentModel;
using System.Diagnostics;

namespace PitChief.Supervisor.Processes;

public sealed class WindowsProcessHost : IProcessHost
{
    private const string CrewChiefProcessName = "CrewChiefV4";

    public IRunningProcess Start(string exePath, string arguments)
    {
        var process = Process.Start(CreateStartInfo(exePath, arguments))
            ?? throw new InvalidOperationException($"Could not start '{exePath}'.");
        return new SystemRunningProcess(process);
    }

    public IRunningProcess? FindRunning(string exePath)
    {
        IRunningProcess? found = null;
        foreach (var candidate in Process.GetProcessesByName(CrewChiefProcessName))
        {
            if (found is null && IsExe(candidate, exePath))
                found = new SystemRunningProcess(candidate);
            else
                candidate.Dispose();
        }

        return found;
    }

    public async Task<int> RunToExitAsync(string exePath, string arguments, TimeSpan timeout, CancellationToken ct)
    {
        using var process = Process.Start(CreateStartInfo(exePath, arguments))
            ?? throw new InvalidOperationException($"Could not start '{exePath}'.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryKill(process);
            return -1;
        }
    }

    private static ProcessStartInfo CreateStartInfo(string exePath, string arguments) => new()
    {
        FileName = exePath,
        Arguments = arguments,
        WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
        UseShellExecute = false,
    };

    private static bool IsExe(Process process, string exePath)
    {
        try
        {
            var fileName = process.MainModule?.FileName;
            return fileName is not null && string.Equals(fileName, exePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false; // inaccessible (other session or elevated) or already exited
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Already gone.
        }
    }

    private sealed class SystemRunningProcess(Process process) : IRunningProcess
    {
        public int Id { get; } = process.Id;

        public DateTimeOffset StartedAt { get; } = new(process.StartTime);

        public bool HasExited => process.HasExited;

        public WindowHealth CheckWindows()
        {
            try
            {
                if (process.HasExited) return default;

                // CrewChief's windows are hidden (no visible main window), so probe every top-level window it owns.
                return WindowResponsiveness.Check(Id);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return default; // exited while probing
            }
        }

        public WindowHideResult HideWindows()
        {
            try
            {
                return process.HasExited ? default : ProcessWindows.HideWindows(Id);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return default; // exited meanwhile
            }
        }

        public void ShowWindows()
        {
            try
            {
                if (!process.HasExited) ProcessWindows.ShowMainWindow(Id);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // Exited meanwhile: nothing to show.
            }
        }

        public async Task<bool> WaitForExitAsync(TimeSpan timeout, CancellationToken ct)
        {
            if (process.HasExited) return true;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
                return true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return false;
            }
        }

        public void Kill() => TryKill(process);
    }
}
