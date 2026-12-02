using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using PitChief.UI;

namespace PitChief.Host;

/// <summary>The window hosting the Blazor UI. Closing it while CrewChief runs only hides it to the tray.</summary>
/// <remarks>
/// Its title bar is drawn by the UI (WindowChrome hides the system one); <see cref="WindowChromeService"/> carries the
/// caption buttons and the drag area back here.
/// </remarks>
public partial class MainWindow : Window
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    private const int SM_CXSIZEFRAME = 32;
    private const int SM_CYSIZEFRAME = 33;
    private const int SM_CXPADDEDBORDER = 92;

    private readonly AppState _state;

    public MainWindow(IServiceProvider services)
    {
        InitializeComponent();
        _state = services.GetRequiredService<AppState>();
        services.GetRequiredService<WindowChromeService>().Attach(this);
        SourceInitialized += (_, _) => ApplyFrameAttributes();
        StateChanged += (_, _) =>
        {
            FitToScreenWhenMaximized();
            // Minimized, WPF still reports the window visible and WebView2 keeps rendering; hiding the control stops it.
            var minimized = WindowState == WindowState.Minimized;
            WebView.Visibility = minimized ? Visibility.Hidden : Visibility.Visible;
            // Hiding the WebView dropped keyboard focus; give it back once it is visible again, so keys work without a click.
            if (!minimized) _ = Dispatcher.InvokeAsync(() => WebView.Focus(), DispatcherPriority.Input);
        };
        DpiChanged += (_, _) => FitToScreenWhenMaximized();

        // The user is back in PitChief: pages refresh what may have changed meanwhile (e.g. CrewChief's profiles).
        var activation = services.GetRequiredService<WindowActivation>();
        Activated += (_, _) => activation.RaiseActivated();

        // The whole .ico: WPF hands Windows every frame, so the title bar and taskbar get their size at any scaling.
        using (var ico = AppIcon.OpenIco())
            Icon = BitmapFrame.Create(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

        WebView.Services = services;
        WebView.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Routes) });
        WebView.BlazorWebViewInitialized += (_, e) =>
            e.WebView.DefaultBackgroundColor = System.Drawing.ColorTranslator.FromHtml(Theme.Background);
    }

    /// <summary>Set by the app right before the final close; until then closing hides the window or asks to exit.</summary>
    public bool AllowClose { get; set; }

    /// <summary>The user closed the window while no CrewChief run is active: the app should exit.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>The user closed the window while CrewChief runs: it was hidden to the tray.</summary>
    public event EventHandler? HiddenToTray;

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            if (_state.IsCrewChiefActive)
            {
                Hide();
                HiddenToTray?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                // Deferred: the exit closes this window, which WPF forbids while a Closing handler is still running.
                Dispatcher.BeginInvoke(() => ExitRequested?.Invoke(this, EventArgs.Empty));
            }
        }

        base.OnClosing(e);
    }

    /// <summary>Windows 11 rounded corners and a dark hairline border; ignored by older Windows (the call just fails).</summary>
    private void ApplyFrameAttributes()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var corners = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));
        var border = 0x003A2F2A; // COLORREF (0x00BBGGRR) of #2A2F3A
        _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
    }

    /// <summary>
    /// A maximized window without the system frame still extends past the screen by the frame's width; pads the content
    /// by that much so nothing is cut off.
    /// </summary>
    private void FitToScreenWhenMaximized()
    {
        if (WindowState != WindowState.Maximized)
        {
            Root.Padding = new Thickness(0);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var dpiValue = (uint)Math.Round(dpi.PixelsPerInchX);
        var padded = GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpiValue);
        var x = (GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpiValue) + padded) / dpi.DpiScaleX;
        var y = (GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpiValue) + padded) / dpi.DpiScaleY;
        Root.Padding = new Thickness(x, y, x, y);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);
}
