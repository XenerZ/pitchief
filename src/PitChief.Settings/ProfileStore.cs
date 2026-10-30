using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Core;

namespace PitChief.Settings;

/// <summary>
/// Reads CrewChief profile files (<c>{ "userSettings": { ... } }</c>), applies key overrides and keeps
/// timestamped backups of whatever was on disk before each write.
/// </summary>
public sealed class ProfileStore(string profilesFolder, string backupsFolder, IClock clock)
{
    public const int MaxBackupsPerProfile = 10;

    private const string UserSettingsKey = "userSettings";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Profile names (file names without ".json"), sorted; sub-folders such as ControllerData are ignored.</summary>
    public IReadOnlyList<string> ListProfiles()
    {
        if (!Directory.Exists(profilesFolder)) return [];

        return Directory.EnumerateFiles(profilesFolder, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <exception cref="ProfileCorruptException">The file is not valid JSON or its root is not an object.</exception>
    public JsonObject Read(string name)
    {
        var path = ProfilePath(name);
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException("The root of the profile is not a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new ProfileCorruptException(name, path, ex);
        }
    }

    /// <summary>Backs up the current file (if any), then replaces it atomically.</summary>
    public void Write(string name, JsonObject profile)
    {
        var path = ProfilePath(name);
        BackupCurrent(name, path);
        AtomicFile.WriteAllText(path, profile.ToJsonString(WriteOptions));
    }

    /// <summary>
    /// Sets the given keys inside <c>userSettings</c>, working on a fresh read from disk so edits made
    /// elsewhere (e.g. in the original CrewChief window) are preserved. Writes only if a value changed.
    /// </summary>
    /// <returns>True if the file was written.</returns>
    public bool ApplyOverrides(string name, IReadOnlyDictionary<string, JsonNode?> overrides)
    {
        var profile = Read(name);

        if (profile[UserSettingsKey] is not JsonObject userSettings)
        {
            userSettings = new JsonObject();
            profile[UserSettingsKey] = userSettings;
        }

        var changed = false;
        foreach (var (key, value) in overrides)
        {
            if (userSettings.TryGetPropertyValue(key, out var existing) && JsonNode.DeepEquals(existing, value))
                continue;

            userSettings[key] = value?.DeepClone();
            changed = true;
        }

        if (!changed) return false;

        Write(name, profile);
        return true;
    }

    private string ProfilePath(string name)
    {
        if (string.IsNullOrWhiteSpace(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.EndsWith('.'))
        {
            throw new ArgumentException($"'{name}' is not a valid profile name.", nameof(name));
        }

        return Path.Combine(profilesFolder, name + ".json");
    }

    private void BackupCurrent(string name, string path)
    {
        if (!File.Exists(path)) return;

        var folder = Path.Combine(backupsFolder, "profiles", name);
        Directory.CreateDirectory(folder);

        var stamp = clock.UtcNow.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var target = Path.Combine(folder, stamp + ".json");

        // Byte-exact copy via a temp file in the same folder, so a backup is never half-written.
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.Copy(path, temp);
        File.Move(temp, target, overwrite: true);

        var stale = Directory.EnumerateFiles(folder, "*.json")
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .SkipLast(MaxBackupsPerProfile)
            .ToList();
        foreach (var file in stale) File.Delete(file);
    }
}
