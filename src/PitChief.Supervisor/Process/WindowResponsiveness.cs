using System.Runtime.InteropServices;

namespace PitChief.Supervisor.Processes;

/// <summary>
/// Detects hung UI of a process by probing every top-level window it owns, hidden ones included.
/// PitChief hides CrewChief's windows (no visible main window), so <c>Process.Responding</c>
/// and <c>MainWindowHandle</c> cannot be used for that.
/// </summary>
internal static partial class WindowResponsiveness
{
    /// <summary>
    /// Title of the dialog CrewChief shows when its start-up fails (M0/E9). The process keeps pumping messages but
    /// does no work and ignores <c>-c_exit</c>, so the dialog counts as a hang.
    /// </summary>
    public const string FatalStartupErrorTitle = "Fatal error during start up";

    private const uint WmNull = 0;
    private const uint SmtoBlock = 0x1;
    private const uint SmtoAbortIfHung = 0x2;
    private const uint ProbeTimeoutMs = 2000;
    private const int ErrorTimeout = 1460;

    /// <summary>
    /// True when any top-level window of <paramref name="processId"/> is hung or is CrewChief's fatal start-up
    /// error dialog. False when none is, or the process has no top-level windows at all.
    /// </summary>
    public static bool HasHungWindow(int processId)
    {
        foreach (var hWnd in ProcessWindows.TopLevelWindows(processId))
        {
            if (string.Equals(ProcessWindows.GetTitle(hWnd), FatalStartupErrorTitle, StringComparison.Ordinal)
                || IsWindowHung(hWnd))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWindowHung(nint hWnd)
    {
        if (IsHungAppWindow(hWnd)) return true;

        var result = SendMessageTimeoutW(hWnd, WmNull, 0, 0, SmtoAbortIfHung | SmtoBlock, ProbeTimeoutMs, out _);
        return result == 0 && Marshal.GetLastPInvokeError() == ErrorTimeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SendMessageTimeoutW(
        nint hWnd, uint msg, nuint wParam, nint lParam, uint flags, uint timeoutMs, out nuint result);
}
