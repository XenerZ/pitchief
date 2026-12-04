using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.Tests.Fakes;
using PitChief.UI;
using PitChief.UI.Updates;
using PitChief.Voice;

namespace PitChief.Tests.UI;

/// <summary>bUnit context wired like the real host, but with fakes for SimHub, the audio, the voice engine and the shell.</summary>
public sealed class UiTestContext : BunitContext
{
    private readonly CultureInfo? _originalUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
    private readonly CultureInfo? _originalCulture = CultureInfo.DefaultThreadCurrentCulture;
    private bool _servicesBuilt;

    public UiTestContext()
    {
        // FieldTable keeps the player's row in view (Live page).
        JSInterop.SetupVoid("pitchiefField.keepInView", _ => true).SetVoidResult();
        SettingsStore = new AppSettingsStore(Path.Combine(Root, "pitchief.json"));
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public FakeFolderPicker FolderPicker { get; } = new();

    public FakeFilePicker FilePicker { get; } = new();

    public FakeClock Clock { get; } = new();

    public FakeWindowChrome WindowChrome { get; } = new();

    public string RecordingsFolder => Path.Combine(Root, "recordings");

    public string LogsFolder => Path.Combine(Root, "logs");

    /// <summary>The race-state stream the live view subscribes to (a fake: tests push states).</summary>
    public FakeRaceStateStream RaceStream { get; } = new();

    public FakeSimDataSource SimHub { get; } = new();

    /// <summary>What the AC CrewChiefEx check reports (tests never read the real Documents folder).</summary>
    public bool? AcCrewChiefExActive { get; set; }

    public FakeTelemetryService Telemetry { get; } = new();

    public FakeFieldService Field { get; } = new();

    public FakeTelemetryStore TelemetryStore { get; } = new();

    /// <summary>The track data the Telemetry page gets (none by default).</summary>
    public FakeTrackDataService TrackData { get; } = new();

    /// <summary>The ideal line the Telemetry page gets (no edges by default).</summary>
    public FakeIdealLineService IdealLine { get; } = new();

    /// <summary>The radio's audio output (no sound; records what it would play).</summary>
    public FakeAudioOutput Audio { get; } = new();

    /// <summary>The voice packs folder the radio reads (<c>&lt;Root&gt;/voice/&lt;language&gt;</c>); empty until <see cref="InstallVoicePack"/>.</summary>
    public string VoiceFolder => Path.Combine(Root, "voice");

    public RadioService Radio => EnsureServices().GetRequiredService<RadioService>();

    /// <summary>The voice engine's install: fake downloads and commands, in <see cref="EngineFolder"/>.</summary>
    public FakeDownloader InstallDownloads { get; } = new();

    public FakeCommandRunner InstallRunner { get; } = new();

    /// <summary>The engine the generation service gets (no Python).</summary>
    public FakeVoiceEngine VoiceEngine { get; } = new();

    /// <summary>What GitHub's latest release says (tests never reach the network).</summary>
    public FakeReleaseHandler Releases { get; } = new();

    public FakeDownloader UpdateDownloads { get; } = new() { Content = "setup"u8.ToArray() };

    public List<string> LaunchedSetups { get; } = [];

    public UpdateService Updates => EnsureServices().GetRequiredService<UpdateService>();

    public string EngineFolder => Path.Combine(Root, "voicegen");

    /// <summary>Makes the engine count as installed; call before the installer is first read.</summary>
    public void MarkEngineReady()
    {
        Directory.CreateDirectory(EngineFolder);
        File.WriteAllText(Path.Combine(EngineFolder, "installed.json"), "{}");
    }

    public VoiceLibrary Voices => EnsureServices().GetRequiredService<VoiceLibrary>();

    public VoiceGenService VoiceGen => EnsureServices().GetRequiredService<VoiceGenService>();

    /// <summary>A pack with silent clips for <paramref name="ids"/> in <see cref="VoiceFolder"/>/<paramref name="language"/>.</summary>
    public void InstallVoicePack(string language, params string[] ids)
    {
        using var pack = new PitChief.Tests.TestSupport.VoicePackFolder(ids, language: language);
        var target = Path.Combine(VoiceFolder, language);
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(pack.Path)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
    }

    public TelemetryBridge Bridge => EnsureServices().GetRequiredService<TelemetryBridge>();

    public DiagnosticsMonitor Monitor => EnsureServices().GetRequiredService<DiagnosticsMonitor>();

    public AppSettingsStore SettingsStore { get; }

    public AppState State => EnsureServices().GetRequiredService<AppState>();

    public AppController Controller => EnsureServices().GetRequiredService<AppController>();

    public void SaveSettings(AppSettings settings) => SettingsStore.Save(settings);

    /// <summary>Starts the real bridge with the fake SimHub source.</summary>
    public async Task StartBridgeAsync()
    {
        await Bridge.StartAsync(CancellationToken.None);
        Assert.True(Bridge.IsStarted, Bridge.StartError);
    }

    private IServiceProvider EnsureServices()
    {
        if (!_servicesBuilt)
        {
            _servicesBuilt = true;
            Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            Services.AddSingleton<IClock>(Clock);
            Services.AddSingleton(SettingsStore);
            Services.AddSingleton<IFolderPicker>(FolderPicker);
            Services.AddSingleton<IFilePicker>(FilePicker);
            Services.AddSingleton(new DiagnosticsFolders(LogsFolder, RecordingsFolder));
            Services.AddSingleton(sp =>
            {
                var service = new BridgeService(new RaceStateBuilder(Clock, new FuelStrategy()), Clock, SimHub);
                return new TelemetryBridge(
                    service, sp.GetRequiredService<DiagnosticsFolders>(), Clock,
                    sp.GetRequiredService<ILogger<TelemetryBridge>>());
            });
            Services.AddSingleton(sp => new DiagnosticsMonitor(
                sp.GetRequiredService<TelemetryBridge>(), sp.GetRequiredService<ITelemetryStore>(),
                () => AcCrewChiefExActive));
            Services.AddSingleton<IRaceStateStream>(RaceStream);
            Services.AddSingleton<ITelemetryService>(Telemetry);
            Services.AddSingleton<IFieldService>(Field);
            Services.AddSingleton<ITelemetryStore>(TelemetryStore);
            Services.AddSingleton<IReferenceCatalog>(sp => new ReferenceCatalog(sp.GetRequiredService<ITelemetryStore>()));
            Services.AddSingleton<ITrackDataService>(TrackData);
            Services.AddSingleton<PitChief.Telemetry.Ideal.IIdealLineService>(IdealLine);
            Services.AddSingleton<TimeProvider>(new PitChief.Tests.TestSupport.StoppedTimeProvider());
            Services.AddSingleton<ILapAnalyzer, LapAnalyzer>();
            Services.AddSingleton<AppState>();
            Services.AddSingleton<Texts>();
            Services.AddSingleton<IWindowChrome>(WindowChrome);
            Services.AddSingleton<AppController>();
            Services.AddSingleton<IAudioOutput>(Audio);
            Services.AddSingleton(sp => new VoiceLibrary(Path.Combine(Root, "voices"), VoiceFolder, sp.GetRequiredService<TimeProvider>()));
            Services.AddSingleton(sp => new RadioService(
                RaceStream, Field, SettingsStore, Audio, sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<RadioService>>(), sp.GetRequiredService<VoiceLibrary>())
            {
                Delay = (_, _) => Task.CompletedTask,
            });
            Services.AddSingleton(sp => new UpdateService(
                new HttpClient(Releases), UpdateDownloads, new Version(0, 1, 0), file => { LaunchedSetups.Add(file); return Task.CompletedTask; },
                Path.Combine(Root, "updates"), sp.GetRequiredService<ILogger<UpdateService>>()));
            Services.AddSingleton(sp => new VoiceEngineInstaller(
                EngineFolder, Path.Combine(Root, "app-voicegen"), InstallDownloads, InstallRunner, _ => 50L << 30,
                _ => Task.FromResult(new EngineHello("cuda", 10)), sp.GetRequiredService<ILogger<VoiceEngineInstaller>>())
            {
                UvSha256 = InstallDownloads.ContentSha256,
            });
            Services.AddSingleton(sp => new VoiceGenService(
                sp.GetRequiredService<VoiceLibrary>(), () => VoiceEngine, sp.GetRequiredService<VoiceEngineInstaller>(), RaceStream,
                sp.GetRequiredService<RadioService>(), SettingsStore, VoiceFolder, _ => 50L << 30, sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<VoiceGenService>>()));
        }

        return Services;
    }

    /// <summary>Renders <typeparamref name="T"/> after registering the services.</summary>
    public IRenderedComponent<T> RenderWithServices<T>(Action<ComponentParameterCollectionBuilder<T>>? parameters = null)
        where T : Microsoft.AspNetCore.Components.IComponent
    {
        EnsureServices();
        return Render(parameters);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;

        CultureInfo.DefaultThreadCurrentUICulture = _originalUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = _originalCulture;
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class FakeFolderPicker : IFolderPicker
{
    public string? NextResult { get; set; }

    public string? PickFolder(string? initialFolder) => NextResult;
}

public sealed class FakeFilePicker : IFilePicker
{
    public string? NextResult { get; set; }

    /// <summary>When set, <see cref="PickFile"/> throws it (e.g. the native dialog failed).</summary>
    public Exception? Throw { get; set; }

    public string? PickFile(string? initialFolder, string description, string extension)
        => Throw is { } e ? throw e : NextResult;

    /// <summary>What the Save dialog returns (null = cancelled).</summary>
    public string? NextSave { get; set; }

    public string? SaveFile(string description, string extension, string fileName) => NextSave;
}

