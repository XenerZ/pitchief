using System.ComponentModel;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using PitChief.UI;

namespace PitChief.Host;

/// <summary>The window hosting the Blazor UI. Closing it while CrewChief runs only hides it to the tray.</summary>
public partial class MainWindow : Window
{
    private readonly AppState _state;

    public MainWindow(IServiceProvider services)
    {
        InitializeComponent();
        _state = services.GetRequiredService<AppState>();

        // The user is back in PitChief: pages refresh what may have changed meanwhile (e.g. CrewChief's profiles).
        var activation = services.GetRequiredService<WindowActivation>();
        Activated += (_, _) => activation.RaiseActivated();

        using (var png = new MemoryStream(AppIcon.CreatePng(64)))
            Icon = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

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
}
