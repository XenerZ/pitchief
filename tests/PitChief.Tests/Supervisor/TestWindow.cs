using System.Runtime.InteropServices;

namespace PitChief.Tests.Supervisor;

/// <summary>
/// A real top-level window owned by the test process, created on its own thread that pumps messages, so it behaves
/// like another application's window (cross-thread <c>WM_GETTEXT</c>, <c>ShowWindow</c> and hang probes all work).
/// Off-screen, tool-window style (no taskbar button). Dispose destroys it and ends the thread.
/// </summary>
internal sealed partial class TestWindow : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WmQuit = 0x0012;
    private const uint WmApp = 0x8000;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _created = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _actions = new();
    private uint _threadId;
    private Exception? _error;

    private TestWindow(string title, bool visible)
    {
        _thread = new Thread(() => Run(title, visible)) { IsBackground = true, Name = $"TestWindow '{title}'" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_created.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test window was not created.");
        if (_error is not null) throw new InvalidOperationException("Could not create test window.", _error);
    }

    public nint Handle { get; private set; }

    public bool IsVisible => IsWindowVisible(Handle);

    public static TestWindow Create(string title, bool visible) => new(title, visible);

    /// <summary>Waits until the window's visibility is <paramref name="visible"/> (ShowWindow from another thread may be asynchronous).</summary>
    public bool WaitUntilVisible(bool visible)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (IsVisible != visible)
        {
            if (DateTime.UtcNow > deadline) return false;
            Thread.Sleep(10);
        }

        return true;
    }

    /// <summary>
    /// Makes the window's thread stop pumping messages (so the window is hung) until <paramref name="release"/> is
    /// set. Dispose only after releasing.
    /// </summary>
    public void Hang(ManualResetEventSlim release)
    {
        using var blocked = new ManualResetEventSlim();
        _actions.Enqueue(() =>
        {
            blocked.Set();
            // Spin: a managed wait on an STA thread would pump sent messages and keep the window responsive.
            while (!release.IsSet) Thread.SpinWait(10_000);
        });
        PostThreadMessageW(_threadId, WmApp, 0, 0);
        if (!blocked.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test window thread did not block.");
    }

    public void Dispose()
    {
        PostThreadMessageW(_threadId, WmQuit, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(10));
        _created.Dispose();
    }

    private void Run(string title, bool visible)
    {
        try
        {
            _threadId = GetCurrentThreadId();
            Handle = CreateWindowExW(
                WsExToolWindow, "STATIC", title, WsPopup | (visible ? WsVisible : 0),
                -10000, -10000, 10, 10, 0, 0, 0, 0);
            if (Handle == 0) throw new InvalidOperationException($"CreateWindowExW failed: {Marshal.GetLastPInvokeError()}");
        }
        catch (Exception ex)
        {
            _error = ex;
            _created.Set();
            return;
        }

        _created.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.Hwnd == 0 && msg.Message == WmApp)
            {
                if (_actions.TryDequeue(out var action)) action();
                continue;
            }

            TranslateMessage(in msg);
            DispatchMessageW(in msg);
        }

        DestroyWindow(Handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
        public uint Private;
    }

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out Msg msg, nint hWnd, uint filterMin, uint filterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Msg msg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Msg msg);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint threadId, uint msg, nuint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}
