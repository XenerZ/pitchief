namespace PitChief.Core;

public sealed record CrewChiefPaths(string InstallFolder, string DocumentsFolder)
{
    public string ExePath => Path.Combine(InstallFolder, "CrewChiefV4.exe");

    public string ProfilesFolder => Path.Combine(DocumentsFolder, "Profiles");

    public string ControllerDataFolder => Path.Combine(ProfilesFolder, "ControllerData");

    public string DebugLogsFolder => Path.Combine(DocumentsFolder, "DebugLogs");

    public string MqttConfigPath => Path.Combine(DocumentsFolder, "mqtt_telemetry.json");

    public string SoundPackVersionPath => Path.Combine(DocumentsFolder, "Sounds", "sound_pack_version_info.txt");

    public static string DefaultDocumentsFolder()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CrewChiefV4");
}
