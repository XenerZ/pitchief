using PitChief.Core;

namespace PitChief.Settings.Controllers;

/// <summary>
/// CrewChief's button assignments per profile: <c>Profiles\ControllerData\&lt;profile&gt;.json</c> (M0/E6). Every
/// change is preceded by a backup in <c>backups\controllerdata\&lt;profile&gt;</c>.
/// </summary>
public sealed partial class ControllerDataStore(string controllerDataFolder, string backupsFolder, IClock clock)
{
    public bool Exists(string profile) => File.Exists(PathOf(profile));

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

    /// <summary>Backs up, then deletes the controller data; nothing happens when there is none.</summary>
    public void Delete(string profile)
    {
        if (!Exists(profile)) return;
        Backup(profile);
        File.Delete(PathOf(profile));
    }

    private string? Backup(string profile) => BackupFiles.Create(PathOf(profile), BackupFolder(profile), clock);

    private string BackupFolder(string profile) => Path.Combine(backupsFolder, "controllerdata", profile);

    private string PathOf(string profile) => Path.Combine(controllerDataFolder, profile + ".json");
}
