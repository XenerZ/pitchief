using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Settings.Apply;
using PitChief.Settings.Controllers;
using PitChief.Settings.Draft;
using PitChief.Settings.Profiles;
using PitChief.Settings.Schema;

namespace PitChief.UI;

/// <summary>
/// The settings screen's state, shared by the page and the "pending changes" bar: the schema (with the installed
/// CrewChief's defaults), the profile operations and the apply coordinator, ticked once a second.
/// </summary>
public sealed class SettingsSession : IDisposable
{
    private readonly AppState _state;
    private readonly ProfileStore _profiles;
    private readonly ILogger<SettingsSession> _logger;
    private readonly Timer _timer;
    private SchemaCatalog? _catalog;
    private string? _catalogInstall;

    public SettingsSession(
        AppState state,
        ProfileStore profiles,
        ControllerDataStore controllers,
        AppSettingsStore settings,
        SupervisorCrewChiefControl crewChief,
        RaceDrivingStatus driving,
        IClock clock,
        ILoggerFactory loggers)
    {
        _state = state;
        _profiles = profiles;
        Controllers = controllers;
        CrewChief = crewChief;
        _logger = loggers.CreateLogger<SettingsSession>();
        Coordinator = new ApplyCoordinator(profiles, controllers, crewChief, driving, clock, loggers.CreateLogger<ApplyCoordinator>());
        Profiles = new ProfileManager(profiles, controllers, settings, () => crewChief.Running?.ProfileName);
        Coordinator.Changed += () => Changed?.Invoke();
        crewChief.Changed += Tick;
        driving.Changed += Tick;
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>Raised on any thread; components marshal with <c>InvokeAsync</c>.</summary>
    public event Action? Changed;

    public ApplyCoordinator Coordinator { get; }

    public ProfileManager Profiles { get; }

    public ControllerDataStore Controllers { get; }

    public ICrewChiefControl CrewChief { get; }

    /// <summary>The installed CrewChief's <c>exe.config</c> could not be read; defaults come from the schema.</summary>
    public bool InstallDefaultsMissing { get; private set; }

    /// <summary>The schema; the installed CrewChief's defaults are applied once its folder is known.</summary>
    public SchemaCatalog Catalog
    {
        get
        {
            var folder = _state.Install?.Paths.InstallFolder;
            if (_catalog is not null && _catalogInstall == folder) return _catalog;

            var catalog = SchemaCatalog.LoadEmbedded();
            InstallDefaultsMissing = true;
            if (folder is not null)
            {
                try
                {
                    catalog = catalog.WithInstallDefaults(ExeConfigReader.ReadDefaults(Path.Combine(folder, "CrewChiefV4.exe.config")));
                    InstallDefaultsMissing = false;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
                {
                    _logger.LogWarning(e, "Could not read CrewChief's default settings from {Folder}", folder);
                }
            }

            _catalogInstall = folder;
            return _catalog = catalog;
        }
    }

    /// <summary>Reads <paramref name="profile"/> and makes a fresh draft of it the one being edited.</summary>
    /// <exception cref="ProfileCorruptException">The profile is not valid JSON.</exception>
    public SettingsDraft OpenProfile(string profile)
    {
        var userSettings = _profiles.Read(profile)["userSettings"] as JsonObject ?? [];
        var draft = new SettingsDraft(Catalog, profile, (JsonObject)userSettings.DeepClone());
        Coordinator.Open(draft);
        return draft;
    }

    public void Dispose() => _timer.Dispose();

    private void Tick()
    {
        _ = TickAsync();

        async Task TickAsync()
        {
            try
            {
                await Coordinator.TickAsync();
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "Applying pending settings failed");
            }
        }
    }
}
