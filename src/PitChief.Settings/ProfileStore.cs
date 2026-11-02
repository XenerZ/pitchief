using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Core;

namespace PitChief.Settings;

/// <summary>
/// Reads CrewChief profile files (<c>{ "userSettings": { ... } }</c>), applies key overrides and keeps
/// timestamped backups of whatever was on disk before each write, rename, restore or delete.
/// </summary>
public sealed class ProfileStore(string profilesFolder, string backupsFolder, IClock clock)
{
    public const int MaxBackupsPerProfile = BackupFiles.Keep;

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
    /// <returns>The backup of the previous file, or null when there was none.</returns>
    public string? Write(string name, JsonObject profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var path = ProfilePath(name);
        var backup = Backup(name, path);
        AtomicFile.WriteAllText(path, profile.ToJsonString(WriteOptions));
        return backup;
    }

    /// <summary>
    /// Sets the given keys inside <c>userSettings</c>, working on a fresh read from disk so edits made
    /// elsewhere (e.g. in the original CrewChief window) are preserved. Writes only if a value changed.
    /// </summary>
    /// <returns>True if the file was written.</returns>
    public bool ApplyOverrides(string name, IReadOnlyDictionary<string, JsonNode?> overrides)
        => WriteOverrides(name, overrides, out _);

    /// <summary>As <see cref="ApplyOverrides"/>.</summary>
    /// <returns>The backup made before the write, or null when no value changed.</returns>
    public string? WriteOverrides(string name, IReadOnlyDictionary<string, JsonNode?> overrides)
        => WriteOverrides(name, overrides, out var backup) ? backup : null;

    /// <summary>
    /// Backs up the profile into <c>backups\deleted\profiles\&lt;name&gt;</c>, then deletes it. The deleted copy lives
    /// apart from the regular backups, so a new profile of the same name cannot rotate it away.
    /// </summary>
    /// <exception cref="ProfileNotFoundException">There is no such profile file.</exception>
    public void Delete(string name)
    {
        var path = ExistingPath(name);
        BackupFiles.Create(path, Path.Combine(backupsFolder, "deleted", "profiles", name), clock);
        File.Delete(path);
    }

    /// <summary>Backs up the profile under its old name, then renames the file. A case-only rename is allowed.</summary>
    /// <exception cref="ProfileNotFoundException">There is no such profile file.</exception>
    /// <exception cref="IOException">A different profile named <paramref name="to"/> exists.</exception>
    public void Rename(string from, string to)
    {
        var source = ExistingPath(from);
        var target = ProfilePath(to);
        var caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && File.Exists(target)) throw new IOException($"Profile '{to}' already exists.");

        Backup(from, source);
        File.Move(source, target, overwrite: false);
    }

    /// <summary>Backs up the current file, then puts the content of <paramref name="backupPath"/> back.</summary>
    /// <returns>The backup of the file as it was before the restore, or null when there was no file.</returns>
    public string? RestoreBackup(string name, string backupPath)
    {
        var path = ProfilePath(name);
        var content = File.ReadAllText(backupPath);
        var backup = Backup(name, path);
        AtomicFile.WriteAllText(path, content);
        return backup;
    }

    /// <summary>The newest backup of the profile, or null.</summary>
    public string? LatestBackup(string name) => BackupFiles.Latest(BackupFolder(name));

    private bool WriteOverrides(string name, IReadOnlyDictionary<string, JsonNode?> overrides, out string? backup)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        backup = null;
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

        backup = Write(name, profile);
        return true;
    }

    private string? Backup(string name, string path) => BackupFiles.Create(path, BackupFolder(name), clock);

    private string BackupFolder(string name) => Path.Combine(backupsFolder, "profiles", name);

    private string ExistingPath(string name)
    {
        var path = ProfilePath(name);
        return File.Exists(path) ? path : throw new ProfileNotFoundException(name, path);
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
}
