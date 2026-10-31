using System.Globalization;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Updates;

namespace PitChief.UI;

/// <summary>
/// App-level workflows behind the UI: startup (language, install detection, supervisor adoption, update check), the
/// CrewChief update and the language switch. Pages call this; it updates <see cref="AppState"/>.
/// </summary>
public sealed class AppController(
    AppState state,
    AppSettingsStore settings,
    CrewChiefLocator locator,
    UpdateChecker updateChecker,
    Func<CrewChiefInstall, CrewChiefSession> sessionFactory,
    ShortcutReplacer shortcuts,
    ILogger<AppController> logger)
{
    private readonly Lock _activateLock = new();

    /// <summary>The background update check started by the latest <see cref="ActivateAsync"/>; never faults. Tests await it.</summary>
    public Task UpdateCheck { get; private set; } = Task.CompletedTask;

    public ShortcutReplacer Shortcuts => shortcuts;

    /// <summary>Applies the saved language and, when CrewChief can be found, activates it. Without an install the UI shows onboarding.</summary>
    public async Task StartupAsync(CancellationToken ct)
    {
        ApplyLanguage(settings.Load().Language);

        var install = locator.TryLocate();
        if (install is null)
        {
            logger.LogInformation("CrewChief installation not found; onboarding required");
            return;
        }

        await ActivateAsync(install, ct);
    }

    /// <summary>
    /// Makes <paramref name="install"/> current, creates the supervisor on first use, lets it adopt a running CrewChief and
    /// starts the update check in the background.
    /// </summary>
    public async Task ActivateAsync(CrewChiefInstall install, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(install);
        logger.LogInformation("Using CrewChief {Version} in {Folder}", install.Version, install.Folder);

        CrewChiefSession session;
        lock (_activateLock)
        {
            state.SetInstall(install);
            if (state.Session is null)
            {
                var created = sessionFactory(install);
                created.Supervisor.StatusChanged += LogStatus;
                state.AttachSession(created);
            }

            session = state.Session!;
        }

        try
        {
            await session.Supervisor.InitializeAsync(ct);
            logger.LogInformation("Supervisor initialised: {State}", session.Supervisor.Status.State);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Supervisor initialisation failed");
        }

        UpdateCheck = CheckForUpdatesAsync(install, ct);
    }

    /// <summary>
    /// Installs the release from the update check. On success re-reads the installed version, hides the banner and, when
    /// <see cref="AppSettings.ReplaceShortcuts"/> is on, removes the Start Menu shortcut the MSI re-created, reporting
    /// a failed removal in <see cref="UpdateInstallResult.ShortcutsReplaced"/>. Never throws for a failed install.
    /// </summary>
    public async Task<UpdateInstallResult> InstallUpdateAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var install = state.Install;
        var session = state.Session;
        var info = state.Update?.Available;
        if (install is null || session is null || info is null)
            return new UpdateInstallResult(new UpdateResult(UpdateOutcome.Failed, null, "No update to install."), ShortcutsReplaced: true);

        logger.LogInformation("Installing CrewChief {Version}", info.Version);
        UpdateResult result;
        try
        {
            result = await session.Updater.InstallAsync(info, install, progress, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "CrewChief update failed");
            return new UpdateInstallResult(new UpdateResult(UpdateOutcome.Failed, null, e.Message), ShortcutsReplaced: true);
        }

        if (result.Outcome != UpdateOutcome.Installed)
        {
            logger.LogWarning("CrewChief update failed: {Message} (msi log: {Log})", result.Message, result.MsiLogPath);
            return new UpdateInstallResult(result, ShortcutsReplaced: true);
        }

        logger.LogInformation("CrewChief {Version} installed (msi log: {Log})", info.Version, result.MsiLogPath);
        state.SetInstall(locator.TryFromFolder(install.Folder) ?? install with { Version = info.Version });
        state.SetUpdate(state.Update! with { Available = null });

        // The MSI re-creates CrewChief's Start Menu shortcut; a failed removal is reported so the UI can say so.
        var shortcutsReplaced = !settings.Load().ReplaceShortcuts || await shortcuts.RemoveCrewChiefShortcutsAsync();

        return new UpdateInstallResult(result, shortcutsReplaced);
    }

    /// <summary>Switches the UI language ("pl" or "en"), saves it and re-renders without a restart.</summary>
    public void SetLanguage(string language)
    {
        var culture = ApplyLanguage(language);
        try
        {
            settings.Save(settings.Load() with { Language = culture.Name });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Could not save the language setting");
        }
    }

    /// <summary>Stops supervising (CrewChief keeps running and is adopted on the next start).</summary>
    public async Task ShutdownAsync()
    {
        if (state.Supervisor is IAsyncDisposable disposable) await disposable.DisposeAsync();
    }

    private void LogStatus(SupervisorStatus status)
    {
        if (status.State is SupervisorState.Error)
        {
            logger.LogError(
                "CrewChief status {State} ({Game}, {Profile}): {Message}{NewLine}{LogTail}",
                status.State, status.Request?.GameId, status.Request?.ProfileName, status.Message,
                Environment.NewLine, string.Join(Environment.NewLine, status.LogTail));
        }
        else
        {
            logger.LogInformation(
                "CrewChief status {State} ({Game}, {Profile}) {Message}",
                status.State, status.Request?.GameId, status.Request?.ProfileName, status.Message);
        }
    }

    private CultureInfo ApplyLanguage(string? language)
    {
        var culture = string.Equals(language, AppState.English.Name, StringComparison.OrdinalIgnoreCase)
            ? AppState.English
            : AppState.Polish;

        CultureInfo.DefaultThreadCurrentUICulture = culture;
        state.SetCulture(culture);
        return culture;
    }

    private async Task CheckForUpdatesAsync(CrewChiefInstall install, CancellationToken ct)
    {
        try
        {
            var result = await updateChecker.CheckAsync(install, ct).ConfigureAwait(false);
            if (!result.FeedReachable)
                logger.LogInformation("CrewChief update feed unreachable");
            else if (result.Available is { } available)
                logger.LogInformation("CrewChief update available: {Version}", available.Version);

            state.SetUpdate(result);
        }
        catch (Exception e)
        {
            // An update check must never surface as an error; without a result there is simply no banner.
            logger.LogWarning(e, "CrewChief update check failed");
        }
    }
}
