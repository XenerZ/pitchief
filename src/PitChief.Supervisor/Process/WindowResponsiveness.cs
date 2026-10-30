using System.Runtime.InteropServices;

namespace PitChief.Supervisor.Processes;

/// <summary>
/// Detects hung UI of a process by probing every top-level window it owns, hidden ones included.
/// CrewChief runs minimized to the tray without a visible main window, so <c>Process.Responding</c>
/// and <c>MainWindowHandle</c> cannot be used for that.
/// </summary>
internal static partial class WindowResponsiveness
{
    private const uint WmNull = 0;
    private const uint SmtoBlock = 0x1;
    private const uint SmtoAbortIfHung = 0x2;
    private const uint ProbeTimeoutMs = 2000;
    private const int ErrorTimeout = 1460;

    /// <summary>
    /// True when any top-level window of <paramref name="processId"/> is hung. False when none is hung
    /// or the process has no top-level windows at all.
    /// </summary>
    public static unsafe bool HasHungWindow(int processId)
    {
        var state = new ProbeState((uint)processId);
        var handle = GCHandle.Alloc(state);
        try
        {
            EnumWindows(&EnumCallback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return state.Hung;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int EnumCallback(nint hWnd, nint lParam)
    {
        try
        {
            var state = (ProbeState)GCHandle.FromIntPtr(lParam).Target!;
            GetWindowThreadProcessId(hWnd, out var windowPid);
            if (windowPid != state.ProcessId) return 1;

            if (IsWindowHung(hWnd))
            {
                state.Hung = true;
                return 0; // found one, stop enumerating
            }

            return 1;
        }
        catch (Exception)
        {
            return 0; // never let an exception cross the native boundary
        }
    }

    private static bool IsWindowHung(nint hWnd)
    {
        if (IsHungAppWindow(hWnd)) return true;

        var result = SendMessageTimeoutW(hWnd, WmNull, 0, 0, SmtoAbortIfHung | SmtoBlock, ProbeTimeoutMs, out _);
        return result == 0 && Marshal.GetLastPInvokeError() == ErrorTimeout;
    }

    private sealed class ProbeState(uint processId)
    {
        public uint ProcessId { get; } = processId;

        public bool Hung { get; set; }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SendMessageTimeoutW(
        nint hWnd, uint msg, nuint wParam, nint lParam, uint flags, uint timeoutMs, out nuint result);
}
