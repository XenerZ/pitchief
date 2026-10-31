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

    private const string StampFormat = "yyyyMMdd-HHmmss-fff";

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

    /// <exception cref="ProfileNotFoundException">There is no such profile file.</exception>
    /// <exception cref="ProfileCorruptException">The file is not valid JSON or its root is not an object.</exception>
    public JsonObject Read(string name)
    {
        var path = ProfilePath(name);
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException("The root of the profile is not a JSON object.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ProfileNotFoundException(name, path, ex);
        }
        catch (JsonException ex)
        {
            throw new ProfileCorruptException(name, path, ex);
        }
    }

    /// <summary>Whether the profile file exists (an invalid name never does).</summary>
    public bool Exists(string name)
    {
        try
        {
            return File.Exists(ProfilePath(name));
        }
        catch (ArgumentException)
        {
            return false;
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

        var stamp = clock.UtcNow.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);

        // Byte-exact copy via a temp file in the same folder, so a backup is never half-written.
        var temp = Path.Combine(folder, stamp + "." + Guid.NewGuid().ToString("N") + ".tmp");
        File.Copy(path, temp);
        try
        {
            // Two writes in one millisecond (both launch steps write the profile) get "<stamp>-1", "<stamp>-2", ...;
            // an existing backup, e.g. the one of the file as it was before PitChief, is never overwritten.
            for (var counter = 0; ; counter++)
            {
                var target = Path.Combine(folder, (counter == 0 ? stamp : $"{stamp}-{counter}") + ".json");
                if (File.Exists(target)) continue;

                try
                {
                    File.Move(temp, target, overwrite: false);
                    break;
                }
                catch (IOException) when (File.Exists(target))
                {
                    // Taken between the check and the move; try the next name.
                }
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }

        var stale = Directory.EnumerateFiles(folder, "*.json")
            .OrderBy(f => BackupSortKey(f).Stamp, StringComparer.Ordinal)
            .ThenBy(f => BackupSortKey(f).Counter)
            .SkipLast(MaxBackupsPerProfile)
            .ToList();
        foreach (var file in stale) File.Delete(file);
    }

    /// <summary>Oldest first: by time stamp, then by the same-millisecond counter ("<c>-N</c>" suffix, none = 0).</summary>
    private static (string Stamp, int Counter) BackupSortKey(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return name.Length > StampFormat.Length
               && name[StampFormat.Length] == '-'
               && int.TryParse(name.AsSpan(StampFormat.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var counter)
            ? (name[..StampFormat.Length], counter)
            : (name, 0);
    }
}
