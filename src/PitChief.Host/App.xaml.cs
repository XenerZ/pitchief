using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Live;
using PitChief.UI;
using PitChief.UI.Updates;
using PitChief.Voice;

namespace PitChief.Host;

/// <summary>
/// Startup, tray, exit and global error handling. An unexpected error is logged and shown: the
/// next PitChief start adopts the running instance.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\PitChief.SingleInstance";
    private static readonly string MutexName = AppPaths.IsDev ? @"Local\PitChief.Dev.SingleInstance" : SingleInstanceMutexName;

    private Mutex? _singleInstance;
    private IServiceProvider? _services;
    private ILogger<App>? _logger;
    private AppState? _state;
    private AppController? _controller;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                Texts.Get("AlreadyRunning", System.Globalization.CultureInfo.CurrentUICulture), "PitChief",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        try
        {
            AppPaths.SeedDevSettings();
            _services = CompositionRoot.Build();
            _logger = _services.GetRequiredService<ILogger<App>>();
            RegisterGlobalHandlers();
            _logger.LogInformation("PitChief {Version} starting", typeof(App).Assembly.GetName().Version);

            _state = _services.GetRequiredService<AppState>();
            _controller = _services.GetRequiredService<AppController>();

            // The bridge (SimHub source) starts first: every service below subscribes to it. A failed start is logged
            // and shown in Diagnostics; never throws.
            await _services.GetRequiredService<TelemetryBridge>().StartAsync(CancellationToken.None);

            // Live telemetry analysis subscribes to the bridge; a failure here must not block the rest of the startup.
            try
            {
                await _services.GetRequiredService<ITelemetryService>().StartAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Telemetry service failed to start; live analysis is off");
            }
            try
            {
                await _services.GetRequiredService<IFieldService>().StartAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Field service failed to start; standings are off");
            }
            try
            {
                await _services.GetRequiredService<RadioService>().StartAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Radio failed to start; PitChief's spotter and engineer are silent");
            }
            try
            {
                await _services.GetRequiredService<VoiceGenService>().StartAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Voice generation failed to start; own voices are not generated");
            }
            _services.GetRequiredService<DiagnosticsMonitor>().Start();

            // The saved language, before the first render.
            var startup = _controller.StartupAsync(CancellationToken.None);

            _window = new MainWindow(_services);
            if (AppPaths.IsDev) _window.Title = "PitChief DEV";
            _window.ExitRequested += async (_, _) => await ExitAsync();
            MainWindow = _window;

            _tray = new TrayIcon(_state, Dispatcher);
            _tray.ShowRequested += (_, _) => _window.ShowFromTray();
            _tray.ExitRequested += async (_, _) => await ExitAsync();

            _window.Show();
            await startup;

            // A quiet look for a newer PitChief; the result shows in the banner and in Settings.
            if (!AppPaths.IsDev && _services.GetRequiredService<AppSettingsStore>().Load().CheckUpdates)
                _ = _services.GetRequiredService<UpdateService>().CheckAsync();
        }
        catch (Exception ex)
        {
            ReportUnexpected(ex, "Startup failed");
            if (_window is null) Shutdown(); // nothing to show; with OnExplicitShutdown the process would linger
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Starts the downloaded setup silently and exits PitChief so it can replace the files; the setup starts PitChief again.
    /// </summary>
    public static async Task RunInstallerAndExit(string setup)
    {
        if (AppPaths.IsDev) return;   // a test build must never replace the installed PitChief
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(setup,
            "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS") { UseShellExecute = true })?.Dispose();
        if (Current is App app) await app.Dispatcher.InvokeAsync(app.ExitAsync).Task.Unwrap();
    }

    /// <summary>Exits PitChief.</summary>
    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;

        _logger?.LogInformation("PitChief exiting");
        _tray?.Dispose();
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }

        if (_services is IAsyncDisposable disposable)
        {
            try { await disposable.DisposeAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        Shutdown();
    }

    private void RegisterGlobalHandlers()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true; // keep PitChief running
            ReportUnexpected(e.Exception, "Unhandled exception on the UI thread");
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var exception = e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString());
            _logger?.LogCritical(exception, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
            ShowError(exception);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            _logger?.LogError(e.Exception, "Unobserved task exception");
            Dispatcher.BeginInvoke(() => ShowError(e.Exception));
        };
    }

    private void ReportUnexpected(Exception exception, string context)
    {
        _logger?.LogCritical(exception, "{Context}", context);
        ShowError(exception);
    }

    private void ShowError(Exception exception)
    {
        var culture = _state?.Culture ?? System.Globalization.CultureInfo.CurrentUICulture;
        var text = string.Format(culture, Texts.Get("UnhandledError", culture), exception.Message);
        if (Dispatcher.CheckAccess())
            System.Windows.MessageBox.Show(text, "PitChief", MessageBoxButton.OK, MessageBoxImage.Error);
        else
            Dispatcher.Invoke(() => System.Windows.MessageBox.Show(text, "PitChief", MessageBoxButton.OK, MessageBoxImage.Error));
    }
}
