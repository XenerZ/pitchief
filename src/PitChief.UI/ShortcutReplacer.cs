using Microsoft.Extensions.Logging;
using PitChief.Supervisor.Shortcuts;

namespace PitChief.UI;

/// <summary>Where PitChief's own shortcuts go and what they start.</summary>
/// <param name="PitChiefExe">PitChief's exe (<see cref="Environment.ProcessPath"/> in the host).</param>
/// <param name="DesktopFolder">The user's desktop.</param>
/// <param name="StartMenuFolder">The user's Start Menu "Programs" folder.</param>
public sealed record ShortcutLocations(string PitChiefExe, string DesktopFolder, string StartMenuFolder);

/// <summary>
/// UI-facing wrapper around <see cref="ShortcutManager"/>: never throws, logs every failure and reports success as a bool.
/// </summary>
public sealed class ShortcutReplacer(ShortcutManager manager, ShortcutLocations locations, ILogger<ShortcutReplacer> logger)
{
    /// <summary>
    /// Creates PitChief's shortcuts, then removes CrewChief's (one UAC prompt). True when both succeeded. When creating
    /// failed, CrewChief's shortcuts are kept, so the user is never left without any icon.
    /// </summary>
    public async Task<bool> ReplaceAsync()
    {
        if (!CreatePitChiefShortcuts())
        {
            logger.LogWarning("Kept CrewChief shortcuts because PitChief shortcuts could not be created");
            return false;
        }

        return await RemoveCrewChiefShortcutsAsync();
    }

    public bool CreatePitChiefShortcuts()
    {
        try
        {
            manager.CreatePitChiefShortcuts(locations.PitChiefExe, locations.DesktopFolder, locations.StartMenuFolder);
            logger.LogInformation("Created PitChief shortcuts for {Exe}", locations.PitChiefExe);
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not create PitChief shortcuts");
            return false;
        }
    }

    /// <summary>Removes CrewChief's shortcuts through an elevated delete. False when declined, failed or throwing.</summary>
    public async Task<bool> RemoveCrewChiefShortcutsAsync()
    {
        try
        {
            var removed = await manager.RemoveCrewChiefShortcutsAsync();
            if (removed)
                logger.LogInformation("Removed CrewChief shortcuts");
            else
                logger.LogWarning("CrewChief shortcuts were not removed (UAC declined or delete failed)");
            return removed;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not remove CrewChief shortcuts");
            return false;
        }
    }
}
