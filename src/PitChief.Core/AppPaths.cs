namespace PitChief.Core;

public static class AppPaths
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PitChief");

    public static string LogsFolder { get; } = Path.Combine(DataFolder, "logs");

    public static string BackupsFolder { get; } = Path.Combine(DataFolder, "backups");

    public static string RecordingsFolder { get; } = Path.Combine(DataFolder, "recordings");

    public static string SettingsFile { get; } = Path.Combine(DataFolder, "pitchief.json");
}
