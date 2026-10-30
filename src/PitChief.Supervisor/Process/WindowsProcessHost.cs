using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PitChief.Supervisor.Processes;

public sealed partial class WindowsProcessHost : IProcessHost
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(IntPtr hWnd);

    private sealed class SystemRunningProcess(Process process) : IRunningProcess
    {
        public int Id { get; } = process.Id;

        public DateTimeOffset StartedAt { get; } = new(process.StartTime);

        public bool HasExited => process.HasExited;

        public bool IsHung()
        {
            try
            {
                if (process.HasExited) return false;
                process.Refresh();
                var handle = process.MainWindowHandle;
                return handle != IntPtr.Zero ? IsHungAppWindow(handle) : !process.Responding;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return false; // exited while probing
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
