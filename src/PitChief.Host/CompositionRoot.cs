using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Logging;
using PitChief.Core.Race;
using PitChief.SimHub;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.UI;
using PitChief.UI.Updates;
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
        services.AddSingleton<IFolderPicker, FolderPicker>();
        services.AddSingleton<IFilePicker, FilePicker>();
        services.AddSingleton(DiagnosticsFolders.Default);

        // One bridge for the whole run. App starts it (TelemetryBridge.StartAsync); the container disposes it on exit.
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
            var service = new BridgeService(
                new RaceStateBuilder(bridgeClock, new FuelStrategy()), bridgeClock, sp.GetRequiredService<ISimDataSource>());
            return new TelemetryBridge(
                service, sp.GetRequiredService<DiagnosticsFolders>(), bridgeClock, sp.GetRequiredService<ILogger<TelemetryBridge>>());
        });
        services.AddSingleton(sp => new DiagnosticsMonitor(
            sp.GetRequiredService<TelemetryBridge>(), sp.GetRequiredService<ITelemetryStore>()));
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

        // Updates from the GitHub releases: the downloaded setup runs silently (it closes PitChief and starts it again).
        services.AddSingleton(sp => new UpdateService(
            sp.GetRequiredService<HttpClient>(), new HttpDownloader(sp.GetRequiredService<HttpClient>()),
            typeof(CompositionRoot).Assembly.GetName().Version!, App.RunInstallerAndExit,
            Path.Combine(AppPaths.LocalFolder, "updates"), sp.GetRequiredService<ILogger<UpdateService>>()));

        services.AddSingleton<AppState>();
        services.AddSingleton<Texts>();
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
