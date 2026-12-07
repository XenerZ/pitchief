namespace PitChief.Core;

public static class AppPaths
{
    /// <summary>
    /// A test build next to the installed PitChief (tools/dev/build-dev.ps1 writes the marker file): it has its own
    /// settings, sessions and logs, its own single-instance lock, and never updates itself. The voices and the voice
    /// engine (<see cref="LocalFolder"/>) are shared, so it needs no second install of either.
    /// </summary>
    public static bool IsDev { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "PitChief.dev"));

    private static string Roaming { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PitChief");

    public static string DataFolder { get; } = IsDev ? Roaming + "-Dev" : Roaming;

    /// <summary>A dev build's first start: takes over the installed PitChief's settings (only them), so it starts as the user's app does.</summary>
    public static void SeedDevSettings()
    {
        if (!IsDev || File.Exists(SettingsFile) || !File.Exists(Path.Combine(Roaming, "pitchief.json"))) return;
        Directory.CreateDirectory(DataFolder);
        File.Copy(Path.Combine(Roaming, "pitchief.json"), SettingsFile);
    }

    public static string LogsFolder { get; } = Path.Combine(DataFolder, "logs");


    public static string RecordingsFolder { get; } = Path.Combine(DataFolder, "recordings");

    public static string SettingsFile { get; } = Path.Combine(DataFolder, "pitchief.json");

    /// <summary>Large machine-local data (the voice engine, generated voices): not roamed.</summary>
    public static string LocalFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PitChief");

    public static string VoiceGenFolder { get; } = Path.Combine(LocalFolder, "voicegen");

    public static string VoicesFolder { get; } = Path.Combine(LocalFolder, "voices");
}
