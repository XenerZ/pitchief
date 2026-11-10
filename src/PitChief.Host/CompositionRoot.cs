using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Input;
using PitChief.Core.Logging;
using PitChief.Core.Race;
using PitChief.Host.Input;
using PitChief.Settings;
using PitChief.Settings.Controllers;
using PitChief.SimHub;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;
using PitChief.Supervisor.Shortcuts;
using PitChief.Supervisor.Updates;
using PitChief.Supervisor.Watchdog;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.UI;
using PitChief.Voice;

namespace PitChief.Host;

/// <summary>The only place where PitChief's implementations are created and wired together.</summary>
public static class CompositionRoot
{
    // Free space on the drive that holds the path (0 when the drive cannot be read).
    private static long FreeBytes(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static Uri SimHubAddress(AppSettingsStore settings, ILogger logger)
    {
        var fallback = new AppSettings().SimHubAddress;
        try
        {
            var text = settings.Load().SimHubAddress;
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri)) return uri;
            logger.LogWarning("SimHub address {Address} is not valid; using {Fallback}", text, fallback);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Could not read the SimHub address; using {Fallback}", fallback);
        }

        return new Uri(fallback);
    }

    public static IServiceProvider Build()
    {
        var services = new ServiceCollection();
        var clock = new SystemClock();
        var documentsFolder = CrewChiefPaths.DefaultDocumentsFolder();

        services.AddSingleton<IClock>(clock);
        services.AddLogging(logging => logging
            .SetMinimumLevel(LogLevel.Information)
            .AddProvider(new FileLoggerProvider(AppPaths.LogsFolder, clock)));

        services.AddWpfBlazorWebView();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif

        services.AddSingleton(new AppSettingsStore(AppPaths.SettingsFile));
        services.AddSingleton(_ =>
        {
            var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.Add(
                new ProductInfoHeaderValue("PitChief", typeof(CompositionRoot).Assembly.GetName().Version?.ToString(3)));
            return http;
        });
        services.AddSingleton(sp => new ProfileStore(
            new CrewChiefPaths(string.Empty, documentsFolder).ProfilesFolder, AppPaths.BackupsFolder, sp.GetRequiredService<IClock>()));
        services.AddSingleton(sp => new CrewChiefLocator(
            new WindowsInstallSources(sp.GetRequiredService<AppSettingsStore>()),
            WindowsInstallSources.ReadExeVersion,
            documentsFolder));
        services.AddSingleton(sp => new UpdateChecker(sp.GetRequiredService<HttpClient>(), UpdateChecker.DefaultMirrors));
        services.AddSingleton(_ => new ShortcutManager(
            new WindowsShellLinks(), ShortcutManager.DefaultSearchFolders(), ShortcutManager.ElevatedCmdDelete()));
        services.AddSingleton(_ => new ShortcutLocations(
            Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PitChief.exe"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)));
        services.AddSingleton<ShortcutReplacer>();
        services.AddSingleton<IFolderPicker, FolderPicker>();
        services.AddSingleton<IFilePicker, FilePicker>();
        services.AddSingleton<IButtonListener, DirectInputButtonListener>();
        services.AddSingleton<IKeySender, WindowsKeySender>();
        services.AddSingleton(sp => new ControllerDataStore(
            new CrewChiefPaths(string.Empty, documentsFolder).ControllerDataFolder, AppPaths.BackupsFolder, sp.GetRequiredService<IClock>()));
        services.AddSingleton<SupervisorCrewChiefControl>();
        services.AddSingleton<RaceDrivingStatus>();
        services.AddSingleton<SettingsSession>();
        services.AddSingleton(DiagnosticsFolders.Default);
        services.AddSingleton<IProcessHost, WindowsProcessHost>();

        // One bridge for the whole run. App starts it (TelemetryBridge.StartAsync) before the supervisor is created, and
        // the container disposes it on exit, after AppController.ShutdownAsync has disposed the supervisor.
        // SimHub's web API: its own HttpClient (no shared default headers; the source sets a 1 s timeout per request).
        // The address is read once at startup (Settings → PitChief says a change needs a restart).
        services.AddSingleton<ISimDataSource>(sp =>
        {
            var address = SimHubAddress(sp.GetRequiredService<AppSettingsStore>(), sp.GetRequiredService<ILogger<SimHubSource>>());
            return new SimHubSource(new HttpClient(), () => address, sp.GetRequiredService<IClock>(), sp.GetRequiredService<ILogger<SimHubSource>>());
        });
        services.AddSingleton(sp =>
        {
            var bridgeClock = sp.GetRequiredService<IClock>();
            var radio = new RadioLog();
            var service = new BridgeService(
                new SharedMemoryReader(), new RaceStateBuilder(bridgeClock, new FuelStrategy()), radio, bridgeClock,
                sp.GetRequiredService<ISimDataSource>());
            return new TelemetryBridge(
                service, radio, sp.GetRequiredService<DiagnosticsFolders>(), bridgeClock, sp.GetRequiredService<ILogger<TelemetryBridge>>());
        });
        services.AddSingleton(sp => new DiagnosticsMonitor(
            sp.GetRequiredService<AppState>(), sp.GetRequiredService<TelemetryBridge>(), sp.GetRequiredService<ITelemetryStore>()));
        // The live view reads the race state the bridge folds together (fuel, frame, session). Wrapped so the container
        // does not dispose the bridge's BridgeService a second time (TelemetryBridge owns it).
        services.AddSingleton<IRaceStateStream>(sp => new BridgeRaceStateStream(sp.GetRequiredService<TelemetryBridge>().Service));

        // Telemetry: an unavailable database never stops the service (live delta works from laps kept in memory). App
        // starts the service after the bridge; it is created after the bridge, so the container disposes it first.
        services.AddSingleton<ITelemetryStore>(sp => new SqliteTelemetryStore(
            Path.Combine(AppPaths.DataFolder, "sessions.db"), sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<ILogger<SqliteTelemetryStore>>()));
        services.AddSingleton<ILapAnalyzer, LapAnalyzer>();
        services.AddSingleton<IReferenceCatalog>(sp => new ReferenceCatalog(sp.GetRequiredService<ITelemetryStore>()));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IIdealLineService>(sp => new IdealLineService(sp.GetRequiredService<ITrackDataService>(),
            sp.GetRequiredService<ITelemetryStore>(), sp.GetRequiredService<ILogger<IdealLineService>>()));
        services.AddSingleton<ITrackDataService>(sp => new TrackDataService(sp.GetRequiredService<ITelemetryStore>(),
            sp.GetRequiredService<AppSettingsStore>(), AcFolder.SteamPathFromRegistry, sp.GetRequiredService<ILogger<TrackDataService>>()));
        services.AddSingleton<ITelemetryService>(sp =>
        {
            var bridge = sp.GetRequiredService<TelemetryBridge>().Service;
            return new TelemetryService(
                bridge,
                () => bridge.DeliveringReplay,
                sp.GetRequiredService<ITelemetryStore>(),
                sp.GetRequiredService<ILapAnalyzer>(),
                sp.GetRequiredService<IClock>(),
                sp.GetRequiredService<ILogger<TelemetryService>>());
        });

        // The whole field: rival laps to the same store, live standings. Started after the telemetry service.
        services.AddSingleton<IFieldService>(sp =>
        {
            var bridge = sp.GetRequiredService<TelemetryBridge>().Service;
            return new FieldService(
                bridge,
                () => bridge.DeliveringReplay,
                sp.GetRequiredService<ITelemetryStore>(),
                sp.GetRequiredService<IClock>(),
                sp.GetRequiredService<ILogger<FieldService>>());
        });

        // PitChief's own radio: spotter and engineer from the race state, said with the recorded voice packs next to
        // PitChief.exe (voice/<language>). Started after the field service; nothing is synthesised while driving.
        services.AddSingleton<IAudioOutput, NAudioOutput>();
        // Voices: the built-in Piper packs next to PitChief.exe, the user's own ones in %LOCALAPPDATA%\PitChief\voices.
        services.AddSingleton(sp => new VoiceLibrary(
            AppPaths.VoicesFolder, Path.Combine(AppContext.BaseDirectory, "voice"), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new RadioService(
            sp.GetRequiredService<IRaceStateStream>(),
            sp.GetRequiredService<IFieldService>(),
            sp.GetRequiredService<AppSettingsStore>(),
            sp.GetRequiredService<IAudioOutput>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<RadioService>>(),
            sp.GetRequiredService<VoiceLibrary>()));

        // Own voices (S4a2): the engine is installed only when asked, into %LOCALAPPDATA%\PitChief\voicegen; packs are
        // generated in the background between sessions from the phrase lists next to PitChief.exe (voice\phrases.<lang>.txt).
        services.AddSingleton<IVoiceProcessFactory>(sp => new WindowsVoiceProcessFactory(sp.GetRequiredService<ILogger<WindowsVoiceProcessFactory>>()));
        services.AddSingleton<Func<IVoiceEngine>>(sp => () => new ChatterboxEngine(
            sp.GetRequiredService<IVoiceProcessFactory>(), AppPaths.VoiceGenFolder,
            sp.GetRequiredService<ILogger<ChatterboxEngine>>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new VoiceEngineInstaller(
            AppPaths.VoiceGenFolder,
            Path.Combine(AppContext.BaseDirectory, "voicegen"),
            new HttpDownloader(sp.GetRequiredService<HttpClient>()),
            new ProcessCommandRunner(),
            FreeBytes,
            async ct =>
            {
                await using var engine = sp.GetRequiredService<Func<IVoiceEngine>>()();
                return await engine.StartAsync(ct);
            },
            sp.GetRequiredService<ILogger<VoiceEngineInstaller>>()));
        services.AddSingleton(sp => new VoiceGenService(
            sp.GetRequiredService<VoiceLibrary>(),
            sp.GetRequiredService<Func<IVoiceEngine>>(),
            sp.GetRequiredService<VoiceEngineInstaller>(),
            sp.GetRequiredService<IRaceStateStream>(),
            sp.GetRequiredService<RadioService>(),
            sp.GetRequiredService<AppSettingsStore>(),
            Path.Combine(AppContext.BaseDirectory, "voice"),
            FreeBytes,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<VoiceGenService>>()));

        // The supervisor needs a located install, which onboarding may provide only later, so it is created on demand.
        services.AddSingleton<Func<CrewChiefInstall, CrewChiefSession>>(sp => install =>
        {
            var processHost = sp.GetRequiredService<IProcessHost>();
            var bridge = sp.GetRequiredService<TelemetryBridge>();
            var profiles = sp.GetRequiredService<ProfileStore>();

            // CrewChief is the spotter only: shared memory on (radio log, heartbeat), MQTT off, the game allowed.
            List<IPreLaunchStep> steps =
            [
                new ProfileLaunchStep(profiles),
                new SpotterLaunchStep(profiles, sp.GetRequiredService<ControllerDataStore>(), sp.GetRequiredService<AppSettingsStore>()),
            ];
            IHeartbeatSource heartbeat = NullHeartbeatSource.Instance;
            if (bridge.IsStarted)
            {
                heartbeat = bridge.Service;
            }
            else
            {
                sp.GetRequiredService<ILogger<TelemetryBridge>>().LogWarning(
                    "Supervisor created without the telemetry bridge: no heartbeat");
            }

            var supervisor = new CrewChiefSupervisor(
                new CrewChiefLauncher(processHost, install),
                processHost,
                install,
                new WatchdogPolicy(),
                steps,
                heartbeat,
                sp.GetRequiredService<AppSettingsStore>(),
                sp.GetRequiredService<IClock>());
            var updater = new UpdateInstaller(sp.GetRequiredService<HttpClient>(), processHost, supervisor);
            return new CrewChiefSession(supervisor, updater);
        });

        services.AddSingleton<AppState>();
        services.AddSingleton<Texts>();
        services.AddSingleton<WindowActivation>();
        // The main window attaches itself to it when created (after the container is built).
        services.AddSingleton<WindowChromeService>();
        services.AddSingleton<IWindowChrome>(sp => sp.GetRequiredService<WindowChromeService>());
        services.AddSingleton<AppController>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>The bridge's race-state stream without its lifetime (not disposable, so the container leaves it alone).</summary>
    private sealed class BridgeRaceStateStream(IRaceStateStream inner) : IRaceStateStream
    {
        public RaceState Current => inner.Current;

        public IDisposable Subscribe(Action<RaceState> onState, double maxHz) => inner.Subscribe(onState, maxHz);
    }
}
