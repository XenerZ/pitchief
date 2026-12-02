using System.Globalization;
using System.Net;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Bridge;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Input;
using PitChief.Settings;
using PitChief.Settings.Controllers;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Processes;
using PitChief.Supervisor.Shortcuts;
using PitChief.Supervisor.Updates;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.Tests.Fakes;
using PitChief.UI;
using PitChief.Voice;

namespace PitChief.Tests.UI;

/// <summary>bUnit context wired like the real host, but with fakes for CrewChief, the network and the shell.</summary>
public sealed class UiTestContext : BunitContext
{
    public static readonly Version InstalledVersion = new(4, 19, 4, 8);

    private readonly CultureInfo? _originalUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
    private readonly CultureInfo? _originalCulture = CultureInfo.DefaultThreadCurrentCulture;
    private bool _servicesBuilt;

    public UiTestContext()
    {
        // FieldTable keeps the player's row in view (Live page).
        JSInterop.SetupVoid("pitchiefField.keepInView", _ => true).SetVoidResult();
        Directory.CreateDirectory(ProfilesFolder);
        Directory.CreateDirectory(CrewChiefFolder);
        Directory.CreateDirectory(ShortcutSearchFolder);
        File.WriteAllText(Path.Combine(ProfilesFolder, "PitChief-Spike.json"), """{ "userSettings": {} }""");
        File.WriteAllText(Path.Combine(ProfilesFolder, "Wyścig liga.json"), """{ "userSettings": {} }""");

        Install = new CrewChiefInstall(CrewChiefFolder, InstalledVersion, new CrewChiefPaths(CrewChiefFolder, DocumentsFolder));
        Http = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Status(HttpStatusCode.NotFound))));
        SettingsStore = new AppSettingsStore(Path.Combine(Root, "pitchief.json"));
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public string DocumentsFolder => Path.Combine(Root, "Documents", "CrewChiefV4");

    public string ProfilesFolder => Path.Combine(DocumentsFolder, "Profiles");

    public string CrewChiefFolder => Path.Combine(Root, "CrewChief");

    public string ShortcutSearchFolder => Path.Combine(Root, "StartMenu");

    public CrewChiefInstall Install { get; }

    public FakeCrewChiefSupervisor Supervisor { get; } = new();

    public FakeProcessHost ProcessHost { get; } = new();

    public FakeShellLinks ShellLinks { get; } = new();

    public FakeFolderPicker FolderPicker { get; } = new();

    public FakeFilePicker FilePicker { get; } = new();

    public FakeButtonListener Buttons { get; } = new();

    public FakeKeySender Keys { get; } = new();

    public FakeClock Clock { get; } = new();

    public FakeWindowChrome WindowChrome { get; } = new();

    public string RecordingsFolder => Path.Combine(Root, "recordings");

    public string LogsFolder => Path.Combine(Root, "logs");

    /// <summary>Fake shared memory polled by the bridge (only once the bridge is started).</summary>
    public FakeSharedMemorySource SharedMemory { get; } = new();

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

    public HttpClient Http { get; set; }

    public AppSettingsStore SettingsStore { get; }

    /// <summary>Version reported for any existing <c>CrewChiefV4.exe</c>.</summary>
    public Version ExeVersion { get; set; } = InstalledVersion;

    /// <summary>Called by the elevated shortcut delete; returns its result or throws.</summary>
    public Func<IReadOnlyList<string>, bool> DeleteElevated { get; set; } = _ => true;

    public List<IReadOnlyList<string>> DeleteElevatedCalls { get; } = [];

    public AppState State => EnsureServices().GetRequiredService<AppState>();

    public AppController Controller => EnsureServices().GetRequiredService<AppController>();

    public WindowActivation Activation => EnsureServices().GetRequiredService<WindowActivation>();

    /// <summary>Makes the install known and attaches the fake supervisor, as after a successful startup.</summary>
    public void Activate()
    {
        State.SetInstall(Install);
        State.AttachSession(CreateSession());
    }

    public void SaveSettings(AppSettings settings) => SettingsStore.Save(settings);

    /// <summary>
    /// Starts the real bridge (fake SimHub source) with <paramref name="snapshot"/> in the fake shared memory, and waits
    /// until the bridge's poll has read it.
    /// </summary>
    public async Task StartBridgeAsync(CrewChiefSharedSnapshot? snapshot)
    {
        SharedMemory.Snapshot = snapshot;
        await Bridge.StartAsync(CancellationToken.None);
        Assert.True(Bridge.IsStarted, Bridge.StartError);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!Equals(Bridge.Service.SharedMemory, snapshot) && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        Assert.Equal(snapshot, Bridge.Service.SharedMemory);
    }

    public void AddCrewChiefShortcut()
    {
        var lnk = Path.Combine(ShortcutSearchFolder, "CrewChiefV4.lnk");
        ShellLinks.Create(lnk, Path.Combine(CrewChiefFolder, "CrewChiefV4.exe"), null, null);
    }

    private CrewChiefSession CreateSession()
        => new(Supervisor, new UpdateInstaller(
            Http, ProcessHost, Supervisor, _ => ExeVersion, Path.Combine(Root, "logs"), Path.Combine(Root, "download")));

    private IServiceProvider EnsureServices()
    {
        if (!_servicesBuilt)
        {
            _servicesBuilt = true;
            Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
            Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
            Services.AddSingleton<IClock>(Clock);
            Services.AddSingleton(SettingsStore);
            Services.AddSingleton(sp => new ProfileStore(ProfilesFolder, Path.Combine(Root, "backups"), sp.GetRequiredService<IClock>()));
            Services.AddSingleton(new CrewChiefLocator(
                new NoInstallSources(), path => File.Exists(path) ? ExeVersion : null, DocumentsFolder));
            Services.AddSingleton(_ => new UpdateChecker(Http, [new Uri("https://feed.example.test/auto_update_data.xml")]));
            Services.AddSingleton(new ShortcutManager(ShellLinks, [ShortcutSearchFolder], paths =>
            {
                DeleteElevatedCalls.Add(paths);
                return Task.FromResult(DeleteElevated(paths));
            }));
            Services.AddSingleton(new ShortcutLocations(
                Path.Combine(Root, "PitChief", "PitChief.Host.exe"), Path.Combine(Root, "Desktop"), Path.Combine(Root, "Programs")));
            Services.AddSingleton<ShortcutReplacer>();
            Services.AddSingleton<IFolderPicker>(FolderPicker);
            Services.AddSingleton<IFilePicker>(FilePicker);
            Services.AddSingleton<IButtonListener>(Buttons);
            Services.AddSingleton<IKeySender>(Keys);
            Services.AddSingleton(sp => new ControllerDataStore(
                Path.Combine(ProfilesFolder, "ControllerData"), Path.Combine(Root, "backups"), sp.GetRequiredService<IClock>()));
            Services.AddSingleton<SupervisorCrewChiefControl>();
            Services.AddSingleton<RaceDrivingStatus>();
            Services.AddSingleton<SettingsSession>();
            Services.AddSingleton(new DiagnosticsFolders(LogsFolder, RecordingsFolder));
            Services.AddSingleton(sp =>
            {
                var radio = new RadioLog();
                var service = new BridgeService(SharedMemory, new RaceStateBuilder(Clock, new FuelStrategy()), radio, Clock, SimHub);
                return new TelemetryBridge(
                    service, radio, sp.GetRequiredService<DiagnosticsFolders>(), Clock,
                    sp.GetRequiredService<ILogger<TelemetryBridge>>());
            });
            Services.AddSingleton(sp => new DiagnosticsMonitor(
                sp.GetRequiredService<AppState>(), sp.GetRequiredService<TelemetryBridge>(), sp.GetRequiredService<ITelemetryStore>(),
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
            Services.AddSingleton<Func<CrewChiefInstall, CrewChiefSession>>(_ => _ => CreateSession());
            Services.AddSingleton<AppState>();
            Services.AddSingleton<Texts>();
            Services.AddSingleton<IProcessHost>(ProcessHost);
            Services.AddSingleton<WindowActivation>();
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
        Http.Dispose();
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class NoInstallSources : IInstallSources
    {
        public string? ConfiguredFolder() => null;

        public string? RegistryInstallLocation() => null;

        public IEnumerable<string> StartMenuShortcutTargets() => [];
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
}

public sealed class FakeSharedMemorySource : ISharedMemorySource
{
    private volatile CrewChiefSharedSnapshot? _snapshot;

    public CrewChiefSharedSnapshot? Snapshot
    {
        get => _snapshot;
        set => _snapshot = value;
    }

    public CrewChiefSharedSnapshot? TryRead() => _snapshot;
}
