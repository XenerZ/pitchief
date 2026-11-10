namespace PitChief.Core;

public static class AppPaths
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PitChief");

    public static string LogsFolder { get; } = Path.Combine(DataFolder, "logs");

    public static string BackupsFolder { get; } = Path.Combine(DataFolder, "backups");

    public static string RecordingsFolder { get; } = Path.Combine(DataFolder, "recordings");

    public static string SettingsFile { get; } = Path.Combine(DataFolder, "pitchief.json");

    /// <summary>Large machine-local data (the voice engine, generated voices): not roamed.</summary>
    public static string LocalFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PitChief");

    public static string VoiceGenFolder { get; } = Path.Combine(LocalFolder, "voicegen");

    public static string VoicesFolder { get; } = Path.Combine(LocalFolder, "voices");
}
