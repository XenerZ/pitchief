using System.Globalization;
using PitChief.Core;

namespace PitChief.Supervisor.Updates;

/// <summary>Compares the installed voice-message pack with the latest one in the update feed.</summary>
public static class SoundPackStatus
{
    /// <summary>The installed pack version from <c>sound_pack_version_info.txt</c>; null when missing or unreadable.</summary>
    public static int? ReadInstalledVersion(CrewChiefPaths paths)
    {
        try
        {
            var text = File.ReadAllText(paths.SoundPackVersionPath).Trim();
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True only when both versions are known and the installed one is older.</summary>
    public static bool IsOutdated(CrewChiefPaths paths, int? latest)
        => latest is { } latestVersion && ReadInstalledVersion(paths) is { } installed && installed < latestVersion;
}
