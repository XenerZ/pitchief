using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PitChief.UI;

namespace PitChief.Host;

/// <summary>
/// <see cref="IWindowChrome"/> for the main window: what the system title bar did before the HTML title bar replaced it.
/// One instance per app; <see cref="MainWindow"/> attaches itself when it is created.
/// </summary>
/// <remarks>
/// Commands are posted to the window's dispatcher instead of run inline: they arrive from a BlazorWebView event and the
/// drag (a modal move loop) or a close (which may show a message box) must not run nested inside WebView2's callback.
/// </remarks>
public sealed partial class WindowChromeService : IWindowChrome
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    private const int SM_CXDOUBLECLK = 36;
    private const int SM_CYDOUBLECLK = 37;

    private Window? _window;
    private readonly CaptionClicks _clicks = new((int)GetDoubleClickTime(), GetSystemMetrics(SM_CXDOUBLECLK), GetSystemMetrics(SM_CYDOUBLECLK));
    private volatile bool _maximized;
    private volatile bool _active;

    public bool IsMaximized => _maximized;

    public bool IsActive => _active;

    public event Action? StateChanged;

    public event Action? ActiveChanged;

    public void Attach(Window window)
    {
        _window = window;
        _maximized = window.WindowState == WindowState.Maximized;
        _active = IsActiveNow(window);
        window.StateChanged += (_, _) =>
        {
            _maximized = window.WindowState == WindowState.Maximized;
            StateChanged?.Invoke();
            UpdateActive(window);
        };
        window.Activated += (_, _) => UpdateActive(window);
        window.Deactivated += (_, _) => UpdateActive(window);
        window.IsVisibleChanged += (_, _) => UpdateActive(window); // hidden to the tray
    }

    public void ShowSystemMenu() => Post(window =>
    {
        // The cursor in device pixels, converted to the window's DIPs as SystemCommands.ShowSystemMenu expects.
        if (!GetCursorPos(out var cursor)) return;
        var source = PresentationSource.FromVisual(window);
        var point = source?.CompositionTarget is { } target
            ? target.TransformFromDevice.Transform(new Point(cursor.X, cursor.Y))
            : new Point(cursor.X, cursor.Y);
        SystemCommands.ShowSystemMenu(window, point);
    });

    // Minimized or hidden counts as inactive: the UI then pauses its animations.
    private static bool IsActiveNow(Window window)
        => window.IsActive && window.IsVisible && window.WindowState != WindowState.Minimized;

    private void UpdateActive(Window window)
    {
        var active = IsActiveNow(window);
        if (active == _active) return;
        _active = active;
        ActiveChanged?.Invoke();
    }

    public void Minimize() => Post(SystemCommands.MinimizeWindow);

    public void ToggleMaximize() => Post(window =>
    {
        if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
        else SystemCommands.MaximizeWindow(window);
    });

    // The window's own Close: OnClosing hides to the tray while CrewChief runs, or starts the normal exit.
    public void Close() => Post(window => window.Close());

    // As the system caption does: a double click (system time and distance) maximizes or restores; any other press
    // hands the button to Windows' move loop, which also gives edge snapping and drag-to-restore from maximized.
    public void PressCaption() => Post(window =>
    {
        if (GetCursorPos(out var cursor) && _clicks.Press(Environment.TickCount64, cursor.X, cursor.Y))
        {
            if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
            else SystemCommands.MaximizeWindow(window);
            return;
        }
        if (Mouse.LeftButton != MouseButtonState.Pressed) return; // released before the command arrived: no drag
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0) return;

        Mouse.Capture(null);
        ReleaseCapture();
        SendMessageW(hwnd, WM_NCLBUTTONDOWN, HTCAPTION, 0);
    });

    private void Post(Action<Window> command)
    {
        if (_window is not { } window) return;
        window.Dispatcher.BeginInvoke(() => command(window));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReleaseCapture();

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, int msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
