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
    /// does no work and ignores <c>-c_exit</c>, so the dialog counts as a hang, with no startup grace.
    /// </summary>
    public const string FatalStartupErrorTitle = "Fatal error during start up";

    private const uint WmNull = 0;
    private const uint SmtoBlock = 0x1;
    private const uint SmtoAbortIfHung = 0x2;
    private const uint ProbeTimeoutMs = 2000;
    private const int ErrorTimeout = 1460;

    /// <summary>
    /// Probes the top-level windows of <paramref name="processId"/>, stopping at the first hung one: whether one is CrewChief's fatal start-up error
    /// dialog and whether any is hung. Both false when neither is, or the process has no top-level windows at all.
    /// Costs up to <see cref="ProbeTimeoutMs"/> (one unresponsive window).
    /// </summary>
    public static WindowHealth Check(int processId)
        => Check(ProcessWindows.TopLevelWindows(processId), IsWindowHung, ProcessWindows.GetTitle);

    /// <summary>The probe loop behind <see cref="Check(int)"/>, with the window probes injectable for tests.</summary>
    internal static WindowHealth Check(IEnumerable<nint> windows, Func<nint, bool> isHung, Func<nint, string> getTitle)
    {
        var fatalDialog = false;
        var unresponsive = false;
        foreach (var hWnd in windows)
        {
            // One hung window is enough: probing the rest would cost up to 2 s each (several for a WinForms app) and
            // stretch the watchdog tick. The fatal dialog keeps pumping messages, so a hung window is never it, and
            // skipping its title also avoids a WM_GETTEXT that would block on a hung thread of this process.
            if (isHung(hWnd))
            {
                unresponsive = true;
                break;
            }

            fatalDialog |= string.Equals(getTitle(hWnd), FatalStartupErrorTitle, StringComparison.Ordinal);
        }

        return new WindowHealth(fatalDialog, unresponsive);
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
