using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Core;

namespace PitChief.Settings.Controllers;

/// <summary>
/// CrewChief's button assignments per profile: <c>Profiles\ControllerData\&lt;profile&gt;.json</c> (M0/E6). Every
/// change is preceded by a backup in <c>backups\controllerdata\&lt;profile&gt;</c>.
/// </summary>
public sealed class ControllerDataStore(string controllerDataFolder, string backupsFolder, IClock clock)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public bool Exists(string profile) => File.Exists(PathOf(profile));

    /// <summary>The profile's controller data; an empty file when there is none.</summary>
    /// <exception cref="ProfileCorruptException">The file is not a JSON object.</exception>
    public ControllerDataFile Read(string profile)
    {
        var path = PathOf(profile);
        if (!File.Exists(path)) return ControllerDataFile.Empty;

        try
        {
            return new ControllerDataFile(JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException("The root of the controller data is not a JSON object."));
        }
        catch (JsonException ex)
        {
            throw new ProfileCorruptException(profile, path, ex);
        }
    }

    /// <summary>Backs up the current file (if any), then replaces it atomically.</summary>
    /// <returns>The backup of the previous file, or null when there was none.</returns>
    public string? Write(string profile, ControllerDataFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var backup = Backup(profile);
        AtomicFile.WriteAllText(PathOf(profile), file.ToJson().ToJsonString(WriteOptions));
        return backup;
    }

    /// <summary>Backs up the current file, then puts the content of <paramref name="backupPath"/> back.</summary>
    public string? RestoreBackup(string profile, string backupPath)
    {
        var content = File.ReadAllText(backupPath);
        var backup = Backup(profile);
        AtomicFile.WriteAllText(PathOf(profile), content);
        return backup;
    }

    /// <summary>Copies the controller data of <paramref name="from"/> to a new profile; nothing happens when there is none.</summary>
    public void Copy(string from, string to)
    {
        if (!Exists(from)) return;
        File.Copy(PathOf(from), PathOf(to), overwrite: false);
    }

    /// <summary>Renames the controller data with its profile (backed up under the old name); nothing happens when there is none.</summary>
    public void Rename(string from, string to)
    {
        if (!Exists(from)) return;
        Backup(from);
        File.Move(PathOf(from), PathOf(to), overwrite: string.Equals(from, to, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Backs up into <c>backups\deleted\controllerdata\&lt;profile&gt;</c>, then deletes the controller data; nothing
    /// happens when there is none.
    /// </summary>
    public void Delete(string profile)
    {
        if (!Exists(profile)) return;
        BackupFiles.Create(PathOf(profile), Path.Combine(backupsFolder, "deleted", "controllerdata", profile), clock);
        File.Delete(PathOf(profile));
    }

    private string? Backup(string profile) => BackupFiles.Create(PathOf(profile), BackupFolder(profile), clock);

    private string BackupFolder(string profile) => Path.Combine(backupsFolder, "controllerdata", profile);

    private string PathOf(string profile) => Path.Combine(controllerDataFolder, profile + ".json");
}
