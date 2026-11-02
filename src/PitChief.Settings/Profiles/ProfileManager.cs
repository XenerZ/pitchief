using PitChief.Core;
using PitChief.Settings.Controllers;

namespace PitChief.Settings.Profiles;

/// <summary>
/// Profile operations of the settings screen. Keeps each profile's controller data and PitChief's references to the
/// profile (<see cref="AppSettings.LastProfile"/>, <see cref="AppSettings.DefaultProfiles"/>) in step with the file.
/// </summary>
/// <param name="runningProfile">The profile the running CrewChief uses, or null.</param>
public sealed class ProfileManager(
    ProfileStore profiles,
    ControllerDataStore controllers,
    AppSettingsStore settings,
    Func<string?> runningProfile)
{
    /// <summary>CrewChief's own default profile: copied for new profiles, never renamed or deleted.</summary>
    public const string DefaultSettings = "defaultSettings";

    public IReadOnlyList<string> List() => profiles.ListProfiles();

    /// <summary>A new profile: a copy of <paramref name="copyFrom"/> (with its controller data), or of <see cref="DefaultSettings"/>.</summary>
    public void Create(string name, string? copyFrom)
    {
        CheckNewName(name, renaming: null);
        var profile = profiles.Read(copyFrom ?? DefaultSettings);
        DiscardLeftoverControllerData(name);
        profiles.Write(name, profile);
        if (copyFrom is not null) controllers.Copy(copyFrom, name);
    }

    public void Duplicate(string name, string newName) => Create(newName, name);

    public void Rename(string name, string newName)
    {
        CheckEditable(name);
        CheckNewName(newName, renaming: name);

        if (!Same(name, newName)) DiscardLeftoverControllerData(newName);
        profiles.Rename(name, newName);
        controllers.Rename(name, newName);

        var s = settings.Load();
        settings.Save(s with
        {
            LastProfile = Same(s.LastProfile, name) ? newName : s.LastProfile,
            DefaultProfiles = s.DefaultProfiles.ToDictionary(p => p.Key, p => Same(p.Value, name) ? newName : p.Value),
        });
    }

    public void Delete(string name)
    {
        CheckEditable(name);

        profiles.Delete(name);
        controllers.Delete(name);

        var s = settings.Load();
        settings.Save(s with
        {
            LastProfile = Same(s.LastProfile, name) ? null : s.LastProfile,
            DefaultProfiles = s.DefaultProfiles.Where(p => !Same(p.Value, name)).ToDictionary(p => p.Key, p => p.Value),
        });
    }

    /// <summary>Makes <paramref name="name"/> the profile the Start page picks for <paramref name="gameId"/>; null clears it.</summary>
    public void SetDefault(string gameId, string? name)
    {
        var s = settings.Load();
        var defaults = s.DefaultProfiles.ToDictionary(p => p.Key, p => p.Value);
        if (name is null) defaults.Remove(gameId);
        else defaults[gameId] = name;
        settings.Save(s with { DefaultProfiles = defaults });
    }

    /// <summary>The default profile for <paramref name="gameId"/> when it still exists.</summary>
    public string? DefaultFor(string gameId)
        => settings.Load().DefaultProfiles.TryGetValue(gameId, out var name) && profiles.Exists(name) ? name : null;

    // Controller data whose profile file was deleted outside PitChief: kept as a deleted backup, so it neither blocks
    // the new profile's files nor leaks foreign buttons into it.
    private void DiscardLeftoverControllerData(string name)
    {
        if (controllers.Exists(name)) controllers.Delete(name);
    }

    private void CheckEditable(string name)
    {
        if (Same(name, DefaultSettings)) throw new ProfileNameException(name, ProfileNameProblem.Reserved);
        if (Same(runningProfile(), name)) throw new ProfileInUseException(name);
    }

    private void CheckNewName(string name, string? renaming)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ProfileNameException(name, ProfileNameProblem.Empty);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name != name.Trim())
            throw new ProfileNameException(name, ProfileNameProblem.InvalidCharacters);
        if (Same(name, DefaultSettings) || IsDeviceName(name)) throw new ProfileNameException(name, ProfileNameProblem.Reserved);
        if (List().Any(p => Same(p, name) && !Same(p, renaming)))
            throw new ProfileNameException(name, ProfileNameProblem.Duplicate);
    }

    // CON, PRN, AUX, NUL, COM1-9, LPT1-9 (also before an extension, "aux.liga"): Windows devices, not files.
    private static bool IsDeviceName(string name)
    {
        var stem = name.Split('.')[0].Trim().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
               || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                   && stem[3] is >= '1' and <= '9');
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
