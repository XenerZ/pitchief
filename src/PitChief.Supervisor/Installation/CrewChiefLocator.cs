using PitChief.Core;

namespace PitChief.Supervisor.Installation;

/// <summary>Where candidate CrewChief install locations come from, in priority order.</summary>
public interface IInstallSources
{
    /// <summary>Folder the user chose explicitly in PitChief settings, if any.</summary>
    string? ConfiguredFolder();

    /// <summary>The <c>InstallLocation</c> registry value written by the CrewChief installer, if present.</summary>
    string? RegistryInstallLocation();

    /// <summary>Full paths to <c>CrewChiefV4.exe</c> targeted by Start Menu shortcuts.</summary>
    IEnumerable<string> StartMenuShortcutTargets();
}

public sealed class CrewChiefLocator(IInstallSources sources, Func<string, Version?> readExeVersion, string documentsFolder)
{
    private const string ExeName = "CrewChiefV4.exe";

    /// <summary>Tries the configured folder, then the registry, then Start Menu shortcuts; returns the first valid install.</summary>
    public CrewChiefInstall? TryLocate()
    {
        foreach (var candidate in Candidates())
        {
            var install = TryFromFolder(candidate);
            if (install is not null) return install;
        }

        return null;
    }

    /// <summary>Validates one folder: it must contain <c>CrewChiefV4.exe</c> with a readable version.</summary>
    public CrewChiefInstall? TryFromFolder(string folder)
    {
        string normalised;
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            normalised = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Trim()));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var exePath = Path.Combine(normalised, ExeName);
        if (!File.Exists(exePath)) return null;

        var version = readExeVersion(exePath);
        return version is null
            ? null
            : new CrewChiefInstall(normalised, version, new CrewChiefPaths(normalised, documentsFolder));
    }

    private IEnumerable<string> Candidates()
    {
        var configured = sources.ConfiguredFolder();
        if (!string.IsNullOrWhiteSpace(configured)) yield return configured;

        var registry = sources.RegistryInstallLocation();
        if (!string.IsNullOrWhiteSpace(registry)) yield return registry;

        foreach (var target in sources.StartMenuShortcutTargets())
        {
            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(directory)) yield return directory;
        }
    }
}
