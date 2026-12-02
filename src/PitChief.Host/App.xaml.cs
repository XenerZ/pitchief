using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Live;
using PitChief.UI;
using PitChief.Voice;

namespace PitChief.Host;

/// <summary>
/// Startup, tray, exit and global error handling. An unexpected error is logged and shown, but never stops CrewChief: the
/// next PitChief start adopts the running instance.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\PitChief.SingleInstance";

    private Mutex? _singleInstance;
    private IServiceProvider? _services;
    private ILogger<App>? _logger;
    private AppState? _state;
    private AppController? _controller;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private bool _exiting;
    private bool _balloonShown;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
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
            _services = CompositionRoot.Build();
            _logger = _services.GetRequiredService<ILogger<App>>();
            RegisterGlobalHandlers();
            _logger.LogInformation("PitChief {Version} starting", typeof(App).Assembly.GetName().Version);

            _state = _services.GetRequiredService<AppState>();
            _controller = _services.GetRequiredService<AppController>();

            // The bridge (SimHub source, CrewChief's shared memory) starts before the supervisor exists: it is the
            // watchdog's heartbeat. A failed start is logged and shown in Diagnostics; never throws.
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

            // Detection runs synchronously up to the first await, so the first render already knows the install.
            var startup = _controller.StartupAsync(CancellationToken.None);

            _window = new MainWindow(_services);
            _window.ExitRequested += async (_, _) => await ExitAsync();
            _window.HiddenToTray += (_, _) => OnHiddenToTray();
            MainWindow = _window;

            _tray = new TrayIcon(_state, Dispatcher);
            _tray.ShowRequested += (_, _) => _window.ShowFromTray();
            _tray.ExitRequested += async (_, _) => await ExitAsync();

            _window.Show();
            await startup;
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

    private void OnHiddenToTray()
    {
        if (_balloonShown || _tray is null || _state is null) return;
        _balloonShown = true;
        _tray.ShowBalloon(Texts.Get("TrayHiddenBalloon", _state.Culture));
    }

    /// <summary>
    /// Exits PitChief. While CrewChief runs the user chooses: stop it, or leave it running with its window shown (it would
    /// otherwise stay invisible, with no tray icon to reach it). Cancel keeps PitChief open.
    /// </summary>
    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;

        try
        {
            if (_state is { IsCrewChiefActive: true, Supervisor: { } supervisor })
            {
                var answer = System.Windows.MessageBox.Show(
                    Texts.Get("ExitStopQuestion", _state.Culture), "PitChief",
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (answer == MessageBoxResult.Cancel)
                {
                    _exiting = false;
                    return;
                }

                if (answer == MessageBoxResult.Yes)
                {
                    _logger?.LogInformation("Exit: stopping CrewChief");
                    await supervisor.StopAsync(CancellationToken.None);
                }
                else
                {
                    _logger?.LogInformation("Exit: leaving CrewChief running and showing its window");
                    await supervisor.ShowCrewChiefWindowAsync();
                }
            }

            if (_controller is not null) await _controller.ShutdownAsync();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error while exiting");
        }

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
            e.Handled = true; // keep PitChief (and CrewChief) running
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
