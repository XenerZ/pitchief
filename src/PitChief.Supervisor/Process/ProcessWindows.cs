using System.Runtime.InteropServices;

namespace PitChief.Supervisor.Processes;

/// <summary>Finds, hides and shows the top-level windows of a process (hidden ones included).</summary>
internal static partial class ProcessWindows
{
    /// <summary>Title prefix of CrewChief's main window ("Crew Chief V4.x ...").</summary>
    public const string MainWindowTitlePrefix = "Crew Chief";

    private const int SwHide = 0;
    private const int SwShow = 5;
    private const int SwRestore = 9;
    private const int MaxTitleLength = 512;

    /// <summary>Every top-level window owned by <paramref name="processId"/>, visible or not, in z-order.</summary>
    public static unsafe IReadOnlyList<nint> TopLevelWindows(int processId)
    {
        var state = new EnumState((uint)processId);
        var handle = GCHandle.Alloc(state);
        try
        {
            EnumWindows(&EnumCallback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return state.Windows;
    }

    /// <summary>
    /// The window's title, or an empty string. Does not block for a window of another process; for a window of
    /// another thread in this process it sends <c>WM_GETTEXT</c>.
    /// </summary>
    public static unsafe string GetTitle(nint hWnd)
    {
        var buffer = stackalloc char[MaxTitleLength];
        var length = GetWindowTextW(hWnd, buffer, MaxTitleLength);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    /// <summary>
    /// Hides every visible top-level window of <paramref name="processId"/> (a splash screen included) and reports
    /// whether any was hidden and whether CrewChief's main window is now down: hidden in this call, or present and
    /// not visible. Uses <c>ShowWindowAsync</c> so a hung CrewChief cannot block the caller.
    /// </summary>
    public static WindowHideResult HideWindows(int processId)
    {
        var anyHidden = false;
        var mainHidden = false;
        foreach (var hWnd in TopLevelWindows(processId))
        {
            var isMain = GetTitle(hWnd).StartsWith(MainWindowTitlePrefix, StringComparison.Ordinal);
            if (!IsWindowVisible(hWnd))
            {
                mainHidden |= isMain;
                continue;
            }

            var hidden = ShowWindowAsync(hWnd, SwHide);
            anyHidden |= hidden;
            mainHidden |= isMain && hidden;
        }

        return new WindowHideResult(anyHidden, mainHidden);
    }

    /// <summary>
    /// Shows and activates the process's main window (see <see cref="SelectMainWindow"/>); false if it has none.
    /// Uses <c>ShowWindowAsync</c> so a hung CrewChief cannot block the caller.
    /// </summary>
    public static bool ShowMainWindow(int processId)
    {
        var windows = TopLevelWindows(processId).Select(hWnd => (hWnd, GetTitle(hWnd))).ToArray();
        var main = SelectMainWindow(windows);
        if (main == 0) return false;

        ShowWindowAsync(main, IsIconic(main) ? SwRestore : SwShow);
        SetForegroundWindow(main);
        return true;
    }

    /// <summary>
    /// The window whose title starts with <see cref="MainWindowTitlePrefix"/>, else the first window with a title,
    /// else 0.
    /// </summary>
    public static nint SelectMainWindow(IReadOnlyList<(nint Handle, string Title)> windows)
    {
        foreach (var (handle, title) in windows)
        {
            if (title.StartsWith(MainWindowTitlePrefix, StringComparison.Ordinal)) return handle;
        }

        foreach (var (handle, title) in windows)
        {
            if (title.Length > 0) return handle;
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int EnumCallback(nint hWnd, nint lParam)
    {
        try
        {
            var state = (EnumState)GCHandle.FromIntPtr(lParam).Target!;
            GetWindowThreadProcessId(hWnd, out var windowPid);
            if (windowPid == state.ProcessId) state.Windows.Add(hWnd);
            return 1;
        }
        catch (Exception)
        {
            return 0; // never let an exception cross the native boundary
        }
    }

    private sealed class EnumState(uint processId)
    {
        public uint ProcessId { get; } = processId;

        public List<nint> Windows { get; } = [];
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint hWnd, char* text, int maxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindowAsync(nint hWnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);
}
