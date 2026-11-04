using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PitChief.Telemetry.Track;

/// <summary>
/// The Assetto Corsa folder: the configured one when it has <c>content/tracks</c>, else the first Steam library
/// (Steam's own folder, then each <c>"path"</c> of <c>steamapps/libraryfolders.vdf</c>) with
/// <c>steamapps/common/assettocorsa/content/tracks</c>. File system and registry come in as functions, so tests never
/// touch the real ones.
/// </summary>
public static partial class AcFolder
{
    public static string? Find(string? configured, Func<string?> steamPath, Func<string, bool> directoryExists, Func<string, string?> readText)
    {
        if (!string.IsNullOrWhiteSpace(configured) && directoryExists(Path.Combine(configured, "content", "tracks"))) return configured;

        if (steamPath() is not { Length: > 0 } steam) return null;
        var libraries = new List<string> { steam };
        if (readText(Path.Combine(steam, "steamapps", "libraryfolders.vdf")) is { } vdf) libraries.AddRange(LibraryPaths(vdf));
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var ac = Path.Combine(library, "steamapps", "common", "assettocorsa");
            if (directoryExists(Path.Combine(ac, "content", "tracks"))) return ac;
        }
        return null;
    }

    /// <summary>Every <c>"path"</c> of a <c>libraryfolders.vdf</c>, backslashes unescaped.</summary>
    public static IReadOnlyList<string> LibraryPaths(string vdf)
        => [.. PathEntry().Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))];

    /// <summary>Steam's folder from <c>HKCU\Software\Valve\Steam\SteamPath</c>; null when Steam is not installed.</summary>
    public static string? SteamPathFromRegistry()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string s && s.Length > 0
                ? s.Replace('/', Path.DirectorySeparatorChar)
                : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex("\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex PathEntry();
}
